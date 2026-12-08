using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using UltimoActo.Core;
using UltimoActo.Network;
using UltimoActo.Player;
using UltimoActo.UI;

namespace UltimoActo.Narrative
{
    /// <summary>
    /// PARTE 1 (Paso B+) — Espejos, Cristales de Ventanas y Cuadros Enmarcados con Reflejo Real,
    /// Presencia Volumétrica 3D (Imagen X) y Abalanzamiento Tipo Jumpscare contra el Cristal:
    /// 1) Superficies soportadas:
    ///    - OvalVanityMirror (Tocador n.º 3 de Elena y Tocador n.º 2 de Mara en Zona 12).
    ///    - RectangularWallMirror (Espejos sobre los lavabos de porcelana en Zona 15).
    ///    - FramedPortraitGlass (Cristal protector sobre cuadros como Portrait_Ballerina_2 en Zona 5
    ///      o Foto_Elenco_1923 en Zona 9: refleja la sala y al jugador sobre el lienzo y, durante la anomalía,
    ///      el interior del cuadro se hunde en 3D revelando a Imagen X y abalanzándose contra el vidrio).
    ///    - DarkWindowPane (Cristales de ventana nocturna como Elena_Window_Glass en Zona 14 o Wash_Small_Window).
    /// 2) Comportamiento inquietante + Jumpscare de impacto en cristal:
    ///    - El reflejo del jugador se retrasa (~0.48 s) cuando se detiene y luego emerge gradualmente Imagen X al fondo.
    ///    - Si el jugador se acerca al espejo/cuadro/ventana (< lungeTriggerDistance) o mantiene la mirada,
    ///      la figura X ejecuta un abalanzamiento súbito en 3D desde el fondo de la cavidad hasta estrellarse a 4 cm
    ///      del cristal con un golpe seco de vidrio/acorde disonante, fogonazo frío y temblor, desvaneciéndose al instante
    ///      y dejando el cristal empañado con vaho y marcas de dedos.
    /// </summary>
    public class VolumetricHauntedMirror : MonoBehaviour
    {
        public static readonly List<VolumetricHauntedMirror> ActiveMirrors = new List<VolumetricHauntedMirror>();

        /// <summary>
        /// Evento global disparado cuando una superficie ejecuta un golpe/jumpscare o aparición para que TensionDirector (Parte 3)
        /// pueda coordinar silencio previo o caída de audio si está activo.
        /// </summary>
        public static event Action<VolumetricHauntedMirror, bool> OnMirrorApparitionEvent;

        [SerializeField] private MirrorHauntingConfig config;

        private Transform mirrorPlaneTransform;
        private Renderer mirrorGlassRenderer;
        private Renderer underlyingPortraitCanvasRenderer;
        private Light nearbyVanityLight;
        private float baseVanityLightIntensity = 1.45f;

        // Materiales del cristal: Volumétrico (cuando el jugador está cerca) vs. Barato (cuando está lejos)
        private Material activeVolumetricGlassMat;
        private Material cheapDistantGlassMat;
        private Texture2D proceduralAgingGrimeTex;

        // Cámara de reflexión planar + anillo de RenderTextures para el retraso del reflejo del jugador
        private Camera planarReflectionCam;
        private RenderTexture liveReflectionRT;
        private RenderTexture[] delayedRingRTs;
        private const int DelayRingFrames = 16;
        private int delayWriteIndex;
        private float nextReflectionCaptureTime;

        // Silueta 3D del propio jugador para que se vea reflejado en su propia cámara de espejo
        private static GameObject sharedLocalPlayerSelfReflectionAvatar;

        // Cavidad oscura interior + Malla 3D desplazada (Capa Principal + Capa de Velo Flotante en Z)
        private GameObject interiorAlcoveRoot;
        private GameObject spectrePrimaryMeshObj;
        private GameObject spectreVeilLayerObj;
        private MeshFilter primaryMeshFilter;
        private MeshFilter veilMeshFilter;
        private Material primarySpectreMat;
        private Material veilLayerMat;
        private Light interiorRimPointLight;

        // Mapas 3D procesados en el Paso A (Frontal y Perfil 3/4)
        private HorrorConceptTextureProcessor.ProcessedHorrorFigureMaps mapsFrontal;
        private HorrorConceptTextureProcessor.ProcessedHorrorFigureMaps mapsProfile34;

        private enum HauntingPhase
        {
            IdleWaiting = 0,
            ReflectionDelayLag = 1,
            GradualManifestation = 2,
            SuddenGlassLungeJumpscare = 3,
            FadingOut = 4,
            CooldownWithBreathTrace = 5
        }

        private HauntingPhase currentPhase = HauntingPhase.IdleWaiting;
        private float phaseTimer;
        private float currentApparitionAlpha;
        private float currentDelayedReflectionBlend;
        private float currentBreathFogAmount;
        private float directStareAccumulator;
        private float cooldownRemaining;
        private int visitEncounterCount;
        private bool wasLookedAtLastFrame;
        private bool journalRecordedThisEncounter;
        private bool lungeTriggeredThisEncounter;
        private Vector3 lungeStartLocalPos;

        private AudioSource mirrorAudioSource;
        private AudioClip subtleGlassWhisperClip;
        private AudioClip glassImpactJumpscareClip;

        // =========================================================================================
        // INSTALACIÓN AUTOMÁTICA EN ESPEJOS, CRISTALES DE VENTANA Y CUADROS SELECCIONADOS
        // =========================================================================================

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void AutoBootstrapReflectiveSurfaces()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
            TryInstallOnReflectiveSurfacesInScene(SceneManager.GetActiveScene());
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            TryInstallOnReflectiveSurfacesInScene(scene);
        }

        public static void TryInstallOnReflectiveSurfacesInScene(Scene scene)
        {
            if (scene.name == "MainMenu") return;

            // 1. ESPEJO OVALADO PRINCIPAL: Tocador n.º 3 de Elena Vesper (Zona 12 — Sala de Tocadores)
            InstallSurfaceIfPresent(
                targetName: "Tocador_3_Este_Elena_Anomalia",
                cfg: MirrorHauntingConfig.CreateRuntime(
                    id: "mirror_z12_vanity3_elena",
                    targetObjName: "Tocador_3_Este_Elena_Anomalia",
                    category: ReflectiveSurfaceCategory.OvalVanityMirror,
                    zone: "Zona 12 — Sala de Tocadores (Espejo del Tocador n.º 3 de Elena)",
                    worldNormal: Vector3.zero,
                    sizeMeters: new Vector2(1.04f, 1.36f),
                    localOffset: new Vector3(0f, 1.62f, -0.255f),
                    minNight: 0,
                    vis: AnomalyAsymmetricVisibility.BothDifferent,
                    initDepth: 0.44f,
                    closerDepth: 0.18f,
                    enableLunge: true,
                    docId: "doc_s3_mirror_back_note",
                    title: "Un reflejo en el espejo del tocador de Elena…",
                    t1929: "Tu reflejo en el espejo de Elena se ha retrasado… y la figura del velo se ha abalanzado desde el fondo del cristal.",
                    tRuins: "El espejo agrietado de Elena ha vibrado con un golpe seco desde dentro, dejando vaho y marcas sobre el vidrio.",
                    j1929: "observó en 1929 cómo su reflejo en el Tocador n.º 3 se retrasaba antes de que el Espectro del Velo emergiera en 3D y se abalanzara contra el cristal.",
                    jRuins: "observó en las Ruinas al Espectro del Velo golpear desde el interior del espejo agrietado del Tocador n.º 3 y dejar un rastro de vaho húmedo."));

            // 2. ESPEJO OVALADO DE MARA BELL: Tocador n.º 2 Oeste (Zona 12 — Sala de Tocadores, solo Ruinas / Ambos)
            InstallSurfaceIfPresent(
                targetName: "Tocador_2_Oeste_Mara",
                cfg: MirrorHauntingConfig.CreateRuntime(
                    id: "mirror_z12_vanity2_mara",
                    targetObjName: "Tocador_2_Oeste_Mara",
                    category: ReflectiveSurfaceCategory.OvalVanityMirror,
                    zone: "Zona 12 — Sala de Tocadores (Espejo del Tocador n.º 2 de Mara Bell)",
                    worldNormal: Vector3.zero,
                    sizeMeters: new Vector2(1.04f, 1.36f),
                    localOffset: new Vector3(0f, 1.62f, -0.255f),
                    minNight: 0,
                    vis: AnomalyAsymmetricVisibility.OnlyRuins,
                    initDepth: 0.46f,
                    closerDepth: 0.20f,
                    enableLunge: true,
                    docId: "doc_s3_elena_mara_photo",
                    title: "El reflejo cruzado en el tocador de Mara Bell…",
                    t1929: "El espejo de Mara Bell devuelve un reflejo frío con medio segundo de retraso.",
                    tRuins: "Al mirar el espejo de Mara Bell en las Ruinas, la figura velada emerge detrás de tu hombro y golpea el azogue.",
                    j1929: "notó un desfase inquietante en el espejo de Mara Bell.",
                    jRuins: "vio en las Ruinas cómo el Espectro del Velo aparecía dentro del espejo de Mara Bell mirando hacia el tocador de Elena."));

            // 3. ESPEJO RECTANGULAR DE LAVABO: Lavabo de Porcelana n.º 2 (Zona 15 — Lavabos y Duchas Antiguas)
            InstallSurfaceIfPresent(
                targetName: "Lavabo_Porcelana_2",
                cfg: MirrorHauntingConfig.CreateRuntime(
                    id: "mirror_z15_washbasin2",
                    targetObjName: "Lavabo_Porcelana_2",
                    category: ReflectiveSurfaceCategory.RectangularWallMirror,
                    zone: "Zona 15 — Lavabos y Duchas (Espejo del Lavabo n.º 2)",
                    worldNormal: Vector3.right, // Muro oeste mirando hacia +X (centro de los lavabos)
                    sizeMeters: new Vector2(0.64f, 0.96f),
                    localOffset: new Vector3(-0.37f, 1.62f, 0f),
                    minNight: 0,
                    vis: AnomalyAsymmetricVisibility.BothDifferent,
                    initDepth: 0.40f,
                    closerDepth: 0.16f,
                    enableLunge: true,
                    docId: "doc_s3_washbasin_inscription",
                    title: "Rostro bajo el velo en el espejo de los lavabos…",
                    t1929: "En el espejo húmedo del lavabo, una figura con velo ha emergido detrás de ti entre el vapor.",
                    tRuins: "¡El espejo oxidado del lavabo ha retumbado desde dentro con el rostro del Espectro del Velo pegado al cristal!",
                    j1929: "vio en 1929 la figura velada aparecer al fondo del espejo rectangular de los lavabos.",
                    jRuins: "sufrió en las Ruinas la aparición súbita del Espectro del Velo golpeando desde dentro el espejo del lavabo n.º 2."));

            // 4. CUADRO CON CRISTAL EN EL PASILLO PRINCIPAL: Portrait_Ballerina_2 (Zona 5 — Pasillo Principal, X=3.7, Z=52)
            InstallSurfaceIfPresent(
                targetName: "Portrait_Ballerina_2",
                cfg: MirrorHauntingConfig.CreateRuntime(
                    id: "portrait_z5_hallway_glass2",
                    targetObjName: "Portrait_Ballerina_2",
                    category: ReflectiveSurfaceCategory.FramedPortraitGlass,
                    zone: "Zona 5 — Pasillo Principal (Cristal del Retrato Histórico II)",
                    worldNormal: Vector3.left, // En muro este (X=3.7) mirando hacia -X (centro del pasillo)
                    sizeMeters: new Vector2(1.16f, 1.62f),
                    localOffset: Vector3.zero,
                    minNight: 0,
                    vis: AnomalyAsymmetricVisibility.BothDifferent,
                    initDepth: 0.42f,
                    closerDepth: 0.16f,
                    enableLunge: true,
                    docId: "doc_s3_contradictory_photo",
                    title: "La pintura que nos observa tras el cristal del pasillo…",
                    t1929: "El cristal del cuadro del Pasillo Principal ha reflejado una figura en relieve donde solo debía haber pintura…",
                    tRuins: "¡La figura velada dentro del cuadro del Pasillo Principal se ha abalanzado en 3D contra el cristal protector!",
                    j1929: "vio en 1929 cómo tras el cristal barnizado del Retrato Histórico II del Pasillo Principal el lienzo cobraba profundidad 3D revelando al Espectro del Velo.",
                    jRuins: "vio en las Ruinas cómo del interior del Retrato Histórico II del Pasillo Principal se abalanzaba el Espectro del Velo contra el cristal del marco."));

            // 5. FOTOGRAFÍA ENMARCADA CON CRISTAL EN SALA DE ESPERA: Foto_Elenco_1923 (Zona 9 — Sala de Espera, X=-11.3, Z=30)
            InstallSurfaceIfPresent(
                targetName: "Foto_Elenco_1923",
                cfg: MirrorHauntingConfig.CreateRuntime(
                    id: "portrait_z9_troupe1923_glass",
                    targetObjName: "Foto_Elenco_1923",
                    category: ReflectiveSurfaceCategory.FramedPortraitGlass,
                    zone: "Zona 9 — Sala de Espera (Cristal de la Fotografía del Elenco 1923)",
                    worldNormal: Vector3.left, // Muro este de Sala de Espera (X=-11.3) mirando hacia -X (interior de Sala de Espera)
                    sizeMeters: new Vector2(2.45f, 1.75f),
                    localOffset: Vector3.zero,
                    minNight: 0,
                    vis: AnomalyAsymmetricVisibility.BothDifferent,
                    initDepth: 0.45f,
                    closerDepth: 0.18f,
                    enableLunge: true,
                    docId: "doc_photo_note",
                    title: "El hueco vacío en el cristal de la fotografía de 1923…",
                    t1929: "En el cristal de la fotografía del elenco de 1923, el hueco vacío entre las bailarinas ha cobrado relieve real…",
                    tRuins: "¡Del hueco vacío de la fotografía de 1923 ha emergido el Espectro del Velo golpeando el cristal del marco!",
                    j1929: "observó en 1929 cómo en el reflejo del cristal de la fotografía de 1923 aparecía en relieve la figura velada ocupando el espacio vacío entre las bailarinas.",
                    jRuins: "presenció en las Ruinas cómo el Espectro del Velo emergía en 3D desde el fondo del marco de la fotografía de 1923 en la Sala de Espera."));

            // 6. CRISTAL DE VENTANA NOCTURNA: Elena_Window_Glass (Zona 14 — Habitación Privada de Elena Vesper, X=19, Z=65.7)
            InstallSurfaceIfPresent(
                targetName: "Elena_Window_Glass",
                cfg: MirrorHauntingConfig.CreateRuntime(
                    id: "window_z14_elena_bedroom",
                    targetObjName: "Elena_Window_Glass",
                    category: ReflectiveSurfaceCategory.DarkWindowPane,
                    zone: "Zona 14 — Habitación de Elena Vesper (Cristal del Ventanal Norte)",
                    worldNormal: Vector3.back, // Muro norte (Z=65.74) mirando hacia -Z (interior de la habitación de Elena)
                    sizeMeters: new Vector2(2.40f, 2.20f),
                    localOffset: Vector3.zero,
                    minNight: 0,
                    vis: AnomalyAsymmetricVisibility.BothDifferent,
                    initDepth: 0.48f,
                    closerDepth: 0.18f,
                    enableLunge: true,
                    docId: "doc_s3_elena_incomplete_letter",
                    title: "Reflejo en el ventanal nocturno de la habitación de Elena…",
                    t1929: "En el cristal oscuro de la ventana de Elena, detrás de tu reflejo, alguien con velo se ha acercado al vidrio…",
                    tRuins: "¡Una figura velada se ha estrellado desde la oscuridad contra el cristal del ventanal de Elena!",
                    j1929: "vio en 1929 reflejada en el ventanal nocturno de la habitación de Elena Vesper la figura tridimensional del Espectro del Velo.",
                    jRuins: "vio en las Ruinas al Espectro del Velo abalanzarse contra el cristal del ventanal norte de la habitación de Elena dejando vaho sobre el vidrio."));

            // =====================================================================================
            // EXTENSIÓN PASO E — NOCHES II A VIII (MÁS ESPEJOS, CRISTALES Y CUADROS CON CURVA DE INTENSIDAD)
            // =====================================================================================

            // 7. NOCHE II — AULA PRINCIPAL DE BALLET (Zona 16): Gran Espejo Sur n.º 2 (MainStudio_Mirror_Glass_2, X=-13.2, Z=50.34)
            InstallSurfaceIfPresent(
                targetName: "MainStudio_Mirror_Glass_2",
                cfg: MirrorHauntingConfig.CreateRuntime(
                    id: "mirror_n2_z16_main_ballet_studio",
                    targetObjName: "MainStudio_Mirror_Glass_2",
                    category: ReflectiveSurfaceCategory.DarkWindowPane, // Oculta el cubo opaco original y coloca el cristal planar con cavidad 3D
                    zone: "Zona 16 — Aula Principal de Ballet (Gran Espejo Sur n.º 2)",
                    worldNormal: Vector3.forward, // Muro sur mirando hacia +Z (centro del aula de ballet)
                    sizeMeters: new Vector2(2.50f, 3.30f),
                    localOffset: Vector3.zero,
                    minNight: 1,
                    vis: AnomalyAsymmetricVisibility.BothDifferent,
                    initDepth: 0.50f,
                    closerDepth: 0.18f,
                    enableLunge: true,
                    docId: "doc_s4_interrupted_class_notes",
                    title: "El reflejo solista que no sigue a la clase en el Aula de Ballet…",
                    t1929: "En el gran espejo del Aula de Ballet tu reflejo se ha detenido… y la figura velada ha emergido sobre la marca de tiza de Elena.",
                    tRuins: "¡Del gran espejo empañado del Aula de Ballet se ha abalanzado el Espectro del Velo contra la barra de ensayo!",
                    j1929: "vio en 1929 en el gran espejo sur del Aula Principal de Ballet la figura tridimensional del Espectro del Velo sobre la cruz de tiza de Elena.",
                    jRuins: "sufrió en las Ruinas el abalanzamiento del Espectro del Velo desde el interior del gran espejo del Aula Principal de Ballet."));

            // 8. NOCHE II — AULA DE ESPEJOS (Zona 17): Panel Vertical n.º 3 (MirrorPanel_Glass_W_3, X=-37.63, Z=59.0)
            InstallSurfaceIfPresent(
                targetName: "MirrorPanel_Glass_W_3",
                cfg: MirrorHauntingConfig.CreateRuntime(
                    id: "mirror_n2_z17_panel3_azogue",
                    targetObjName: "MirrorPanel_Glass_W_3",
                    category: ReflectiveSurfaceCategory.DarkWindowPane,
                    zone: "Zona 17 — Aula de Espejos (Panel de Azogue n.º 3)",
                    worldNormal: Vector3.right, // Muro oeste mirando hacia +X (centro del Aula de Espejos)
                    sizeMeters: new Vector2(2.15f, 3.60f),
                    localOffset: Vector3.zero,
                    minNight: 1,
                    vis: AnomalyAsymmetricVisibility.BothDifferent,
                    initDepth: 0.46f,
                    closerDepth: 0.16f,
                    enableLunge: true,
                    docId: "doc_s4_mirror_sequence_notes",
                    title: "El Panel n.º 3 del Aula de Espejos y la cámara de resonancia…",
                    t1929: "Al mirar el Panel n.º 3 desde la línea de tiza, tu reflejo tarda medio compás en frenar y revela al Espectro del Velo al fondo.",
                    tRuins: "¡El Panel n.º 3 del Aula de Espejos ha retumbado desde dentro con el impacto del Espectro del Velo!",
                    j1929: "comprobó en 1929 que el Panel n.º 3 del Aula de Espejos retrasa el reflejo medio compás antes de mostrar al Espectro del Velo en profundidad.",
                    jRuins: "vio en las Ruinas al Espectro del Velo golpear desde el interior del Panel n.º 3 del Aula de Espejos dejando marcas en el vaho."));

            // 9. NOCHE III — ESTANCIA PRIVADA DE ISADORA VALE (Zona 48): Tocador Privado de Isadora (Tocador_Privado_Isadora)
            InstallSurfaceIfPresent(
                targetName: "Tocador_Privado_Isadora",
                cfg: MirrorHauntingConfig.CreateRuntime(
                    id: "mirror_n3_z48_isadora_vanity",
                    targetObjName: "Tocador_Privado_Isadora",
                    category: ReflectiveSurfaceCategory.OvalVanityMirror,
                    zone: "Zona 48 — Estancia Privada de Isadora Vale (Tocador de la Directora)",
                    worldNormal: Vector3.zero,
                    sizeMeters: new Vector2(1.04f, 1.36f),
                    localOffset: new Vector3(0f, 1.62f, -0.255f),
                    minNight: 2,
                    vis: AnomalyAsymmetricVisibility.Only1929,
                    initDepth: 0.42f,
                    closerDepth: 0.16f,
                    enableLunge: true,
                    docId: "doc_n3_isadora_private_diary",
                    title: "La mirada acusadora en el espejo privado de Isadora Vale…",
                    t1929: "En el espejo de la alcoba de Isadora no se refleja la directora: la figura velada de Elena te señala desde el fondo del cristal.",
                    tRuins: "El espejo de Isadora tiembla con un eco frío.",
                    j1929: "vio en 1929 dentro del espejo del tocador privado de Isadora Vale la aparición volumétrica del Espectro del Velo reclamando justicia.",
                    jRuins: "registró la anomalía del espejo en la alcoba de Isadora Vale."));

            // 10. NOCHE III — ESTANCIA DE ISADORA (Zona 48): Cristal de la Vitrina de Trofeos (Cristal_Vitrina_Trofeos_1)
            InstallSurfaceIfPresent(
                targetName: "Cristal_Vitrina_Trofeos_1",
                cfg: MirrorHauntingConfig.CreateRuntime(
                    id: "glass_n3_z48_trophy_vitrine",
                    targetObjName: "Cristal_Vitrina_Trofeos_1",
                    category: ReflectiveSurfaceCategory.DarkWindowPane,
                    zone: "Zona 48 — Gabinete de Isadora (Cristal de la Vitrina de Coronas)",
                    worldNormal: Vector3.right, // Muro X=-48.8 mirando hacia +X
                    sizeMeters: new Vector2(1.75f, 1.45f),
                    localOffset: Vector3.zero,
                    minNight: 2,
                    vis: AnomalyAsymmetricVisibility.OnlyRuins,
                    initDepth: 0.40f,
                    closerDepth: 0.15f,
                    enableLunge: true,
                    docId: "doc_n3_isadora_private_diary",
                    title: "Rostro tras el cristal de la vitrina de coronas imperiales…",
                    t1929: "La corona de plata brilla tras el vidrio.",
                    tRuins: "¡Detrás del cristal de la vitrina de trofeos de Isadora ha emergido el rostro velado golpeando el vidrio!",
                    j1929: "examinó la vitrina de coronas en 1929.",
                    jRuins: "vio en las Ruinas al Espectro del Velo abalanzarse desde el interior de la vitrina de coronas de Isadora Vale."));

            // 11. NOCHE III — RETRATO DE JUVENTUD DE ISADORA (Zona 48): Retrato_Isadora_Juventud_Imperial_1898
            InstallSurfaceIfPresent(
                targetName: "Retrato_Isadora_Juventud_Imperial_1898",
                cfg: MirrorHauntingConfig.CreateRuntime(
                    id: "portrait_n3_z48_isadora_1898",
                    targetObjName: "Retrato_Isadora_Juventud_Imperial_1898",
                    category: ReflectiveSurfaceCategory.FramedPortraitGlass,
                    zone: "Zona 48 — Gabinete de Isadora (Cristal del Retrato Imperial de 1898)",
                    worldNormal: Vector3.right, // X=-49.7 mirando hacia +X
                    sizeMeters: new Vector2(1.45f, 2.0f),
                    localOffset: Vector3.zero,
                    minNight: 2,
                    vis: AnomalyAsymmetricVisibility.BothDifferent,
                    initDepth: 0.42f,
                    closerDepth: 0.16f,
                    enableLunge: true,
                    docId: "doc_n3_isadora_private_diary",
                    title: "La sombra bajo el barniz del retrato imperial de Isadora…",
                    t1929: "El cristal del retrato de juventud de Isadora se ha oscurecido revelando al fondo la silueta velada del Cisne Negro.",
                    tRuins: "¡El retrato de Isadora de 1898 se ha desgarrado en profundidad y la figura velada se ha abalanzado contra el cristal!",
                    j1929: "vio en 1929 cómo tras el cristal del retrato imperial de Isadora emergía en relieve la figura velada.",
                    jRuins: "presenció en las Ruinas el abalanzamiento 3D del Espectro del Velo desde el interior del retrato de Isadora Vale."));

            // 12. NOCHE VI — CAMERINO DE MARA BELL (Zona 26): Cristal_Espejo_Mara (X=29.75, Z=91.50)
            InstallSurfaceIfPresent(
                targetName: "Cristal_Espejo_Mara",
                cfg: MirrorHauntingConfig.CreateRuntime(
                    id: "mirror_n6_z26_mara_dressing_room",
                    targetObjName: "Cristal_Espejo_Mara",
                    category: ReflectiveSurfaceCategory.DarkWindowPane,
                    zone: "Zona 26 — Camerino de Mara Bell (Espejo de Bombillas)",
                    worldNormal: Vector3.back, // Muro norte (Z=91.50) mirando hacia -Z (interior del camerino de Mara)
                    sizeMeters: new Vector2(1.56f, 1.46f),
                    localOffset: Vector3.zero,
                    minNight: 5,
                    vis: AnomalyAsymmetricVisibility.BothDifferent,
                    initDepth: 0.42f,
                    closerDepth: 0.15f,
                    enableLunge: true,
                    docId: "doc_s6_mara_hidden_drawer_letter",
                    title: "El reflejo del Compás 48 en el espejo del camerino de Mara…",
                    t1929: "En el espejo iluminado de Mara Bell, tu reflejo se detiene y al fondo aparece Elena con el velo negro mirándote en silencio.",
                    tRuins: "¡El espejo del camerino de Mara ha estallado en vaho cuando el Espectro del Velo se abalanzó desde el fondo!",
                    j1929: "vio en 1929 dentro del espejo del Camerino de Mara Bell la figura tridimensional con velo aguardando el intercambio del Compás 48.",
                    jRuins: "sufrió en las Ruinas el impacto del Espectro del Velo desde el interior del espejo del Camerino de Mara Bell."));

            // 13. NOCHE VI — CAMERINO PRINCIPAL DE ELENA VESPER (Zona 27): Cristal_Espejo_Agrietado_Elena (X=37.25, Z=91.50)
            InstallSurfaceIfPresent(
                targetName: "Cristal_Espejo_Agrietado_Elena",
                cfg: MirrorHauntingConfig.CreateRuntime(
                    id: "mirror_n6_z27_elena_dressing_room",
                    targetObjName: "Cristal_Espejo_Agrietado_Elena",
                    category: ReflectiveSurfaceCategory.DarkWindowPane,
                    zone: "Zona 27 — Camerino de Elena Vesper (Espejo Alto Agrietado)",
                    worldNormal: Vector3.back, // Muro norte (Z=91.50) mirando hacia -Z (interior del camerino de Elena)
                    sizeMeters: new Vector2(1.40f, 1.98f),
                    localOffset: Vector3.zero,
                    minNight: 5,
                    vis: AnomalyAsymmetricVisibility.Both,
                    initDepth: 0.44f,
                    closerDepth: 0.14f,
                    enableLunge: true,
                    docId: "doc_s6_elena_folded_score",
                    title: "La presencia atrapada en el espejo alto del camerino de Elena…",
                    t1929: "¡En el espejo alto del camerino de Elena la figura del velo se ha acercado desde el fondo hasta tocar el cristal por dentro!",
                    tRuins: "¡Del espejo agrietado del camerino de Elena se ha abalanzado el Espectro del Velo dejando sus dedos marcados en el vaho!",
                    j1929: "vio en 1929 al Espectro del Velo emerger a tamaño real dentro del espejo alto del Camerino de Elena Vesper y golpear el cristal.",
                    jRuins: "vio en las Ruinas al Espectro del Velo abalanzarse desde el fondo del espejo agrietado del Camerino de Elena Vesper."));
        }

        public static void InstallSurfaceIfPresent(string targetName, MirrorHauntingConfig cfg)
        {
            GameObject targetObj = GameObject.Find(targetName);
            if (targetObj == null || cfg == null) return;
            if (targetObj.GetComponent<VolumetricHauntedMirror>() != null) return;

            MirrorAnomalyController legacyCtrl = targetObj.GetComponent<MirrorAnomalyController>();
            if (legacyCtrl != null) legacyCtrl.enabled = false;

            Transform legacySilhouette = targetObj.transform.Find("Mirror_Anomaly_Silhouette");
            if (legacySilhouette != null) legacySilhouette.gameObject.SetActive(false);

            VolumetricHauntedMirror comp = targetObj.AddComponent<VolumetricHauntedMirror>();
            comp.InitializeWithConfig(cfg);
        }

        public void InitializeWithConfig(MirrorHauntingConfig cfg)
        {
            config = cfg;
        }

        private void Awake()
        {
            if (!ActiveMirrors.Contains(this))
            {
                ActiveMirrors.Add(this);
            }
        }

        private void Start()
        {
            if (config == null)
            {
                config = MirrorHauntingConfig.CreateRuntime(
                    "mirror_default",
                    gameObject.name,
                    ReflectiveSurfaceCategory.OvalVanityMirror,
                    "Espejo de la Academia Vesper",
                    Vector3.zero,
                    new Vector2(1.04f, 1.36f),
                    new Vector3(0f, 1.62f, -0.255f),
                    0,
                    AnomalyAsymmetricVisibility.BothDifferent,
                    0.44f,
                    0.18f,
                    true,
                    "doc_s3_mirror_back_note",
                    "Un reflejo en el cristal…",
                    "Tu reflejo se ha retrasado un instante antes de revelar una figura velada al fondo del cristal.",
                    "Al fondo del cristal agrietado ha emergido una figura con velo que golpeó el vidrio desde dentro.",
                    "vio en 1929 un reflejo retrasado seguido de la aparición volumétrica del Espectro del Velo.",
                    "vio en las Ruinas al Espectro del Velo emerger desde el fondo del cristal y dejar una marca de vaho.");
            }

            SetupMirrorGeometryAndShaders();
            SetupAudio();
        }

        private void OnDestroy()
        {
            ActiveMirrors.Remove(this);
            ReleaseReflectionResources();
        }

        // =========================================================================================
        // 1. PREPARACIÓN GEOMÉTRICA SEGÚN CATEGORÍA (ESPEJO OVAL, RECTANGULAR, CUADRO O VENTANA)
        // =========================================================================================

        private void SetupMirrorGeometryAndShaders()
        {
            GameObject oldPose1929 = GameObject.Find("Anom1_Pose1929");
            if (oldPose1929 != null) oldPose1929.SetActive(false);
            GameObject oldShadowRuins = GameObject.Find("Anom1_ShadowRuins");
            if (oldShadowRuins != null) oldShadowRuins.SetActive(false);

            bool isOval = (config.surfaceCategory == ReflectiveSurfaceCategory.OvalVanityMirror);
            bool isPortrait = (config.surfaceCategory == ReflectiveSurfaceCategory.FramedPortraitGlass);
            bool isWindow = (config.surfaceCategory == ReflectiveSurfaceCategory.DarkWindowPane);
            bool isWashbasin = (config.surfaceCategory == ReflectiveSurfaceCategory.RectangularWallMirror);

            // Desactivar u ocultar la superficie estática original que taparía la cavidad 3D interior
            if (isOval)
            {
                Transform originalGlass = transform.Find("Mirror_Glass_Surface");
                if (originalGlass != null && originalGlass.GetComponent<Renderer>() != null)
                {
                    originalGlass.GetComponent<Renderer>().enabled = false;
                }
                Transform originalOvalFrame = transform.Find("Mirror_Frame_Oval");
                if (originalOvalFrame != null)
                {
                    originalOvalFrame.localPosition = new Vector3(0f, 1.62f, -0.78f);
                }
            }
            else if (isWashbasin)
            {
                Transform sinkGlass = transform.Find("Sink_Mirror_Glass");
                if (sinkGlass != null && sinkGlass.GetComponent<Renderer>() != null)
                {
                    sinkGlass.GetComponent<Renderer>().enabled = false;
                }
                Transform sinkFrame = transform.Find("Sink_Mirror_Frame");
                if (sinkFrame != null)
                {
                    sinkFrame.localPosition = new Vector3(-0.78f, 1.62f, 0f);
                }
            }
            else if (isPortrait)
            {
                // En los cuadros (CreateFramedArtPortrait), el objeto padre es el cubo del marco (con escala no uniforme)
                // y el hijo "Oil_Canvas" tiene la pintura. Guardamos su renderer para ocultarlo solo mientras se abre la cavidad 3D.
                Transform oilCanvas = transform.Find("Oil_Canvas");
                if (oilCanvas != null)
                {
                    underlyingPortraitCanvasRenderer = oilCanvas.GetComponent<Renderer>();
                }
            }
            else if (isWindow)
            {
                Renderer winRend = GetComponent<Renderer>();
                if (winRend != null) winRend.enabled = false;
            }

            // Buscar una luz cercana para hacerla parpadear durante la aparición y el jumpscare
            Transform warmLightTr = transform.Find("Vanity_Warm_Light");
            if (warmLightTr != null)
            {
                nearbyVanityLight = warmLightTr.GetComponent<Light>();
            }
            if (nearbyVanityLight == null)
            {
                nearbyVanityLight = FindNearestPointOrSpotLight(transform.position, 6.5f);
            }
            if (nearbyVanityLight != null)
            {
                baseVanityLightIntensity = nearbyVanityLight.intensity;
            }

            // Determinar posición y orientación en espacio de mundo del plano de cristal
            // Nota: para cuadros y ventanas que tienen escalas no uniformes en su GameObject (ej. 0.15, 1.8, 1.3),
            // creamos un nodo raíz con escala mundial (1,1,1) para que la malla 3D y el cristal no sufran deformación.
            Vector3 surfaceWorldPos;
            Vector3 outwardNormalWS;

            if (config.worldOutwardNormal.sqrMagnitude > 0.01f)
            {
                outwardNormalWS = config.worldOutwardNormal.normalized;
            }
            else
            {
                outwardNormalWS = transform.forward;
            }

            if (isPortrait || isWindow)
            {
                surfaceWorldPos = transform.position + outwardNormalWS * 0.085f;
            }
            else
            {
                surfaceWorldPos = transform.TransformPoint(config.localSurfaceOffset);
            }

            // Crear contenedor sin distorsión de escala orientado con +Z mirando hacia el jugador (outwardNormalWS)
            interiorAlcoveRoot = new GameObject("VolumetricSurface_UnscaledRoot_" + config.mirrorId);
            interiorAlcoveRoot.transform.position = surfaceWorldPos;
            interiorAlcoveRoot.transform.rotation = Quaternion.LookRotation(outwardNormalWS, Vector3.up);
            interiorAlcoveRoot.transform.localScale = Vector3.one;

            // Plano de cristal reflectante
            GameObject glassQuad = GameObject.CreatePrimitive(PrimitiveType.Quad);
            glassQuad.name = "VolumetricSurface_AgedGlassQuad";
            glassQuad.transform.SetParent(interiorAlcoveRoot.transform, false);
            glassQuad.transform.localPosition = Vector3.zero;
            // En Unity la cara visible de un Quad mira hacia -Z; lo rotamos 180° en Y para que su cara visible mire hacia +Z (outwardNormalWS)
            glassQuad.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
            glassQuad.transform.localScale = new Vector3(config.surfaceSizeMeters.x, config.surfaceSizeMeters.y, 1f);
            Collider glassCol = glassQuad.GetComponent<Collider>();
            if (glassCol != null) Destroy(glassCol);

            mirrorPlaneTransform = glassQuad.transform;
            mirrorGlassRenderer = glassQuad.GetComponent<Renderer>();

            proceduralAgingGrimeTex = GenerateAgedMirrorGrimeAndFogTexture(256, 256);

            Shader glassShader = Shader.Find("UltimoActo/Horror/VolumetricMirrorGlass");
            Shader fallbackLit = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");

            activeVolumetricGlassMat = new Material(glassShader != null ? glassShader : fallbackLit)
            {
                name = "Mat_VolumetricSurfaceGlass_" + config.mirrorId
            };
            if (activeVolumetricGlassMat.HasProperty("_AgingGrimeTex"))
            {
                activeVolumetricGlassMat.SetTexture("_AgingGrimeTex", proceduralAgingGrimeTex);
            }
            if (activeVolumetricGlassMat.HasProperty("_IsOvalMirror"))
            {
                activeVolumetricGlassMat.SetFloat("_IsOvalMirror", isOval ? 1f : 0f);
            }

            // Si es el cristal de un cuadro, en reposo es un barniz/vidrio semitransparente (opacidad ~0.34) que deja ver la pintura
            // debajo mientras refleja sutilmente la sala; en espejo o ventana oscura es más reflectante (0.86)
            float restingGlassOpacity = isPortrait ? 0.34f : (isWindow ? 0.76f : 0.88f);
            if (activeVolumetricGlassMat.HasProperty("_GlassOpacity"))
            {
                activeVolumetricGlassMat.SetFloat("_GlassOpacity", restingGlassOpacity);
            }

            cheapDistantGlassMat = new Material(fallbackLit)
            {
                name = "Mat_SurfaceGlass_CheapDistant",
                color = isPortrait ? new Color(0.18f, 0.16f, 0.15f, 0.25f) : new Color(0.22f, 0.25f, 0.28f, 1f)
            };
            if (cheapDistantGlassMat.HasProperty("_Smoothness"))
            {
                cheapDistantGlassMat.SetFloat("_Smoothness", 0.88f);
            }
            if (cheapDistantGlassMat.HasProperty("_Metallic"))
            {
                cheapDistantGlassMat.SetFloat("_Metallic", isPortrait ? 0.25f : 0.78f);
            }

            mirrorGlassRenderer.sharedMaterial = isPortrait ? activeVolumetricGlassMat : cheapDistantGlassMat;

            // Cargar/generar los mapas 3D del Paso A para Imagen X (Frontal y Perfil 3/4)
            float figH = Mathf.Clamp(config.surfaceSizeMeters.y * 1.08f, 1.05f, 1.65f);
            mapsFrontal = HorrorConceptTextureProcessor.GetOrBuildFigureMaps(
                HorrorConceptTextureProcessor.HorrorFigurePose.SpectreX_Frontal,
                figH,
                config.meshReliefDisplacementMeters);

            mapsProfile34 = HorrorConceptTextureProcessor.GetOrBuildFigureMaps(
                HorrorConceptTextureProcessor.HorrorFigurePose.SpectreX_Profile34,
                figH,
                config.meshReliefDisplacementMeters);

            BuildInteriorDepthAlcoveAndReliefMeshes(isOval, figH);
        }

        private void BuildInteriorDepthAlcoveAndReliefMeshes(bool isOvalVanity, float figureHeight)
        {
            if (isOvalVanity)
            {
                Transform origFrame = transform.Find("Mirror_Frame_Oval");
                Material frameMat = origFrame != null && origFrame.GetComponent<Renderer>() != null
                    ? origFrame.GetComponent<Renderer>().sharedMaterial
                    : cheapDistantGlassMat;

                const int segments = 24;
                float rx = config.surfaceSizeMeters.x * 0.52f;
                float ry = config.surfaceSizeMeters.y * 0.52f;
                for (int i = 0; i < segments; i++)
                {
                    float a0 = (i / (float)segments) * Mathf.PI * 2f;
                    float a1 = ((i + 1) / (float)segments) * Mathf.PI * 2f;
                    float midA = 0.5f * (a0 + a1);

                    Vector3 p0 = new Vector3(Mathf.Cos(a0) * rx, Mathf.Sin(a0) * ry, 0f);
                    Vector3 p1 = new Vector3(Mathf.Cos(a1) * rx, Mathf.Sin(a1) * ry, 0f);
                    float segLen = Vector3.Distance(p0, p1) + 0.025f;

                    GameObject rimSeg = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    rimSeg.name = "OvalFrameBezel_" + i;
                    rimSeg.transform.SetParent(interiorAlcoveRoot.transform, false);
                    rimSeg.transform.localPosition = new Vector3(Mathf.Cos(midA) * rx, Mathf.Sin(midA) * ry, -0.01f);
                    Vector3 dir = (p1 - p0).normalized;
                    float angZ = Mathf.Atan2(dir.y, dir.x) * Mathf.Rad2Deg;
                    rimSeg.transform.localRotation = Quaternion.Euler(0f, 0f, angZ);
                    rimSeg.transform.localScale = new Vector3(segLen, 0.065f, 0.08f);
                    Collider c = rimSeg.GetComponent<Collider>();
                    if (c != null) Destroy(c);
                    rimSeg.GetComponent<Renderer>().sharedMaterial = frameMat;
                }
            }

            // Pared negra de fondo dentro de la cavidad (-0.52 m detrás del cristal)
            Shader unlitShader = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Unlit/Color") ?? Shader.Find("Standard");
            Material darkChamberMat = new Material(unlitShader)
            {
                color = new Color(0.015f, 0.02f, 0.032f, 1f)
            };

            GameObject backWall = GameObject.CreatePrimitive(PrimitiveType.Cube);
            backWall.name = "MirrorAlcove_DeepBackdrop";
            backWall.transform.SetParent(interiorAlcoveRoot.transform, false);
            backWall.transform.localPosition = new Vector3(0f, 0f, -0.54f);
            backWall.transform.localScale = new Vector3(config.surfaceSizeMeters.x * 1.05f, config.surfaceSizeMeters.y * 1.05f, 0.03f);
            Collider bwCol = backWall.GetComponent<Collider>();
            if (bwCol != null) Destroy(bwCol);
            backWall.GetComponent<Renderer>().sharedMaterial = darkChamberMat;
            backWall.SetActive(false);

            Shader spectreShader = Shader.Find("UltimoActo/Horror/VolumetricReliefSpectre");
            if (spectreShader == null)
            {
                spectreShader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            }

            primarySpectreMat = new Material(spectreShader)
            {
                name = "Mat_SpectreX_PrimaryRelief_" + config.mirrorId
            };
            veilLayerMat = new Material(spectreShader)
            {
                name = "Mat_SpectreX_SecondaryVeilLayer_" + config.mirrorId
            };

            ApplyFigureMapsToMaterial(primarySpectreMat, mapsFrontal, 0.068f, 0.034f, 1.55f);
            ApplyFigureMapsToMaterial(veilLayerMat, mapsFrontal, 0.098f, 0.056f, 1.85f);

            // Posición vertical para que la cabeza, velo, manos y torso superior queden centrados en el cristal
            float baseYOffset = -figureHeight * 0.62f;

            spectrePrimaryMeshObj = new GameObject("SpectreX_Displaced3DMesh_Primary");
            spectrePrimaryMeshObj.transform.SetParent(interiorAlcoveRoot.transform, false);
            spectrePrimaryMeshObj.transform.localPosition = new Vector3(0f, baseYOffset, -config.initialDepthInsideMirror);
            spectrePrimaryMeshObj.transform.localRotation = Quaternion.identity;

            primaryMeshFilter = spectrePrimaryMeshObj.AddComponent<MeshFilter>();
            MeshRenderer primaryRenderer = spectrePrimaryMeshObj.AddComponent<MeshRenderer>();
            primaryRenderer.sharedMaterial = primarySpectreMat;
            primaryRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            if (mapsFrontal != null)
            {
                primaryMeshFilter.sharedMesh = mapsFrontal.displacedReliefMesh;
            }

            // Capa 2 de velo en Z (+5.5 cm hacia el cristal) para paralaje multicapa real
            spectreVeilLayerObj = new GameObject("SpectreX_Displaced3DMesh_OuterVeilLayer");
            spectreVeilLayerObj.transform.SetParent(spectrePrimaryMeshObj.transform, false);
            spectreVeilLayerObj.transform.localPosition = new Vector3(0f, 0.01f, 0.055f);
            spectreVeilLayerObj.transform.localRotation = Quaternion.identity;
            spectreVeilLayerObj.transform.localScale = new Vector3(1.035f, 1.02f, 1.18f);

            veilMeshFilter = spectreVeilLayerObj.AddComponent<MeshFilter>();
            MeshRenderer veilRenderer = spectreVeilLayerObj.AddComponent<MeshRenderer>();
            veilRenderer.sharedMaterial = veilLayerMat;
            veilRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            if (mapsFrontal != null)
            {
                veilMeshFilter.sharedMesh = mapsFrontal.displacedReliefMesh;
            }

            GameObject rimLightObj = new GameObject("MirrorInterior_RimLight");
            rimLightObj.transform.SetParent(interiorAlcoveRoot.transform, false);
            rimLightObj.transform.localPosition = new Vector3(-0.26f, 0.22f, -0.18f);
            interiorRimPointLight = rimLightObj.AddComponent<Light>();
            interiorRimPointLight.type = LightType.Point;
            interiorRimPointLight.range = 2.4f;
            interiorRimPointLight.intensity = 0f;
            interiorRimPointLight.color = new Color(0.58f, 0.78f, 0.98f);
            interiorRimPointLight.shadows = LightShadows.None;

            SetSpectreVisibilityAlpha(0f);
            spectrePrimaryMeshObj.SetActive(false);
        }

        private static void ApplyFigureMapsToMaterial(
            Material mat,
            HorrorConceptTextureProcessor.ProcessedHorrorFigureMaps maps,
            float parallaxScale,
            float vertexBoost,
            float rimIntensity)
        {
            if (mat == null || maps == null) return;
            if (mat.HasProperty("_MainTex")) mat.SetTexture("_MainTex", maps.albedoAlphaTex);
            if (mat.HasProperty("_DepthTex")) mat.SetTexture("_DepthTex", maps.depthHeightTex);
            if (mat.HasProperty("_BumpMap")) mat.SetTexture("_BumpMap", maps.normalMapTex);
            if (mat.HasProperty("_AORimTex")) mat.SetTexture("_AORimTex", maps.aoRimTranslucencyTex);
            if (mat.HasProperty("_ParallaxScale")) mat.SetFloat("_ParallaxScale", parallaxScale);
            if (mat.HasProperty("_VertexReliefBoost")) mat.SetFloat("_VertexReliefBoost", vertexBoost);
            if (mat.HasProperty("_RimIntensity")) mat.SetFloat("_RimIntensity", rimIntensity);
        }

        // =========================================================================================
        // 2. BUCLE PRINCIPAL: RENDIMIENTO, REFLEJO PLANAR, APARICIÓN Y JUMPSCARE DE CRISTAL
        // =========================================================================================

        private void Update()
        {
            Camera playerCam = Camera.main;
            if (playerCam == null || interiorAlcoveRoot == null) return;

            Vector3 camPos = playerCam.transform.position;
            Vector3 mirrorPos = interiorAlcoveRoot.transform.position;
            float distToMirror = Vector3.Distance(camPos, mirrorPos);

            bool isPortrait = (config.surfaceCategory == ReflectiveSurfaceCategory.FramedPortraitGlass);

            // 5. RENDIMIENTO: Si la superficie está lejos, apagar cámara de reflejo y cavidad 3D
            if (distToMirror > config.reflectionActivationDistance)
            {
                if (!isPortrait && mirrorGlassRenderer != null && mirrorGlassRenderer.sharedMaterial != cheapDistantGlassMat)
                {
                    mirrorGlassRenderer.sharedMaterial = cheapDistantGlassMat;
                }
                if (planarReflectionCam != null && planarReflectionCam.enabled)
                {
                    planarReflectionCam.enabled = false;
                }
                if (spectrePrimaryMeshObj != null && spectrePrimaryMeshObj.activeSelf)
                {
                    spectrePrimaryMeshObj.SetActive(false);
                }
                return;
            }

            if (mirrorGlassRenderer != null && mirrorGlassRenderer.sharedMaterial != activeVolumetricGlassMat)
            {
                mirrorGlassRenderer.sharedMaterial = activeVolumetricGlassMat;
            }

            // En interiorAlcoveRoot, +Z (forward) apunta hacia afuera del cristal/cuadro (hacia la sala)
            Vector3 mirrorNormal = interiorAlcoveRoot.transform.forward;
            Vector3 camToMirror = (mirrorPos - camPos).normalized;
            float lookDot = Vector3.Dot(playerCam.transform.forward, camToMirror);
            bool playerInFrontOfMirror = Vector3.Dot(camPos - mirrorPos, mirrorNormal) > 0.12f;

            if (playerInFrontOfMirror && lookDot > 0.10f)
            {
                EnsureReflectionResourcesReady();
                UpdatePlanarReflectionCamera(playerCam, mirrorPos, mirrorNormal);
            }

            EraVisual localEra = EraVisualManager.Instance != null ? EraVisualManager.Instance.CurrentEra : EraVisual.Glory1929;
            bool isRuins = (localEra == EraVisual.Ruins);
            UpdateShaderLightingAndEraUniforms(playerCam, isRuins);

            UpdateHauntingStateMachine(playerCam, distToMirror, lookDot, playerInFrontOfMirror, localEra);
        }

        private void UpdateHauntingStateMachine(
            Camera playerCam,
            float dist,
            float lookDot,
            bool inFront,
            EraVisual localEra)
        {
            int currentNight = NightManager.Instance != null ? NightManager.Instance.CurrentNightIndex : 0;
            bool nightAllowed = currentNight >= config.minNightIndex && currentNight <= config.maxNightIndex;
            bool eraAllowed = IsVisibleInEra(config.eraVisibility, localEra);

            if (currentBreathFogAmount > 0f &&
                currentPhase != HauntingPhase.GradualManifestation &&
                currentPhase != HauntingPhase.SuddenGlassLungeJumpscare)
            {
                float decayRate = 1f / Mathf.Max(4f, config.postAnomalyFogDuration);
                currentBreathFogAmount = Mathf.Max(0f, currentBreathFogAmount - decayRate * Time.deltaTime);
            }

            if (cooldownRemaining > 0f)
            {
                cooldownRemaining -= Time.deltaTime;
            }

            bool flashOn = FlashlightController.Instance != null &&
                           FlashlightController.Instance.HasFlashlight &&
                           FlashlightController.Instance.IsOn &&
                           FlashlightController.Instance.Battery > 0f;

            switch (currentPhase)
            {
                case HauntingPhase.IdleWaiting:
                    currentApparitionAlpha = Mathf.MoveTowards(currentApparitionAlpha, 0f, Time.deltaTime * 1.8f);
                    currentDelayedReflectionBlend = Mathf.MoveTowards(currentDelayedReflectionBlend, 0f, Time.deltaTime * 2.0f);

                    if (!nightAllowed || !eraAllowed || !inFront || cooldownRemaining > 0f)
                    {
                        break;
                    }

                    bool validDistance = dist >= config.minTriggerDistance && dist <= config.maxTriggerDistance;
                    bool validLookAngle = lookDot >= config.minLookDot;

                    if (validDistance && validLookAngle)
                    {
                        BeginAnomalyEncounter(localEra);
                    }
                    break;

                case HauntingPhase.ReflectionDelayLag:
                    phaseTimer += Time.deltaTime;
                    currentDelayedReflectionBlend = Mathf.MoveTowards(currentDelayedReflectionBlend, 0.92f, Time.deltaTime * 3.8f);

                    if (phaseTimer >= config.reflectionLagSeconds)
                    {
                        currentPhase = HauntingPhase.GradualManifestation;
                        phaseTimer = 0f;
                        directStareAccumulator = 0f;
                        if (mirrorAudioSource != null && subtleGlassWhisperClip != null && !mirrorAudioSource.isPlaying)
                        {
                            mirrorAudioSource.PlayOneShot(subtleGlassWhisperClip, 0.38f);
                        }
                    }
                    break;

                case HauntingPhase.GradualManifestation:
                    phaseTimer += Time.deltaTime;
                    currentDelayedReflectionBlend = Mathf.MoveTowards(currentDelayedReflectionBlend, 0.32f, Time.deltaTime * 0.9f);

                    if (lookDot < 0.38f)
                    {
                        if (wasLookedAtLastFrame && phaseTimer < 3.0f)
                        {
                            ShiftSpectrePositionWhileUnwatched();
                        }
                        if (lookDot < 0.14f || phaseTimer >= 3.2f)
                        {
                            TransitionToFadeOut();
                            break;
                        }
                    }
                    wasLookedAtLastFrame = (lookDot >= 0.45f);

                    if (lookDot >= config.directStareDot || dist < 1.35f)
                    {
                        directStareAccumulator += Time.deltaTime * (flashOn ? 1.05f : 0.82f);
                    }
                    else
                    {
                        directStareAccumulator = Mathf.Max(0f, directStareAccumulator - Time.deltaTime * 0.35f);
                    }

                    float angleSweetSpot = Mathf.Clamp01(1.0f - Mathf.Abs(lookDot - 0.76f) * 1.8f);
                    float targetAlpha = Mathf.Lerp(0.86f, 0.99f, angleSweetSpot);
                    currentApparitionAlpha = Mathf.MoveTowards(currentApparitionAlpha, targetAlpha, Time.deltaTime * 1.05f);

                    if (config.leaveBreathFogAndHandTrace)
                    {
                        currentBreathFogAmount = Mathf.MoveTowards(currentBreathFogAmount, 0.20f, Time.deltaTime * 0.16f);
                    }

                    if (nearbyVanityLight != null)
                    {
                        float flicker = Mathf.PerlinNoise(Time.time * 15f, 1.7f);
                        nearbyVanityLight.intensity = baseVanityLightIntensity * Mathf.Lerp(0.28f, 1.15f, flicker);
                    }

                    if (!journalRecordedThisEncounter && currentApparitionAlpha >= 0.55f && phaseTimer >= 0.55f)
                    {
                        journalRecordedThisEncounter = true;
                        RecordMirrorEncounterInSharedJournal(localEra);
                    }

                    // DISPARADOR DE JUMPSCARE CONTRA EL CRISTAL:
                    // Si el jugador se acerca al espejo/cuadro/ventana (< lungeTriggerDistance) mirándolo de frente
                    // o si sostiene la mirada fijamente hasta el límite, la figura X se abalanza desde el fondo del espejo contra el vidrio!
                    bool triggerCloseLunge = config.enableSuddenGlassLungeJumpscare &&
                                             !lungeTriggeredThisEncounter &&
                                             phaseTimer >= 0.75f &&
                                             lookDot >= 0.72f &&
                                             (dist <= config.lungeTriggerDistance || directStareAccumulator >= config.maxDirectStareSeconds);

                    if (triggerCloseLunge)
                    {
                        TriggerSuddenGlassLungeJumpscare();
                        break;
                    }

                    if (directStareAccumulator >= (config.maxDirectStareSeconds + 1.1f) || phaseTimer >= 7.0f)
                    {
                        TransitionToFadeOut();
                    }
                    break;

                case HauntingPhase.SuddenGlassLungeJumpscare:
                    // Abalanzamiento ultrarrápido (0.34 s) desde el fondo (-0.45 m) hasta pegarse a 4 cm del cristal (-0.04 m)
                    // con expansión de escala, golpe acústico de vidrio y fogonazo de Rim Light antes de cortarse en seco
                    phaseTimer += Time.deltaTime;
                    float lungeT = Mathf.Clamp01(phaseTimer / 0.28f);
                    float lungeCurve = 1f - Mathf.Pow(1f - lungeT, 3f);

                    currentApparitionAlpha = 1.0f;
                    if (spectrePrimaryMeshObj != null)
                    {
                        Vector3 targetImpactPos = new Vector3(
                            Mathf.Sin(Time.time * 55f) * 0.025f,
                            lungeStartLocalPos.y + 0.06f,
                            -0.045f);
                        spectrePrimaryMeshObj.transform.localPosition = Vector3.Lerp(lungeStartLocalPos, targetImpactPos, lungeCurve);
                        float scalePunch = Mathf.Lerp(1.0f, 1.24f, lungeCurve);
                        spectrePrimaryMeshObj.transform.localScale = new Vector3(scalePunch, scalePunch, 1.35f);
                    }

                    if (interiorRimPointLight != null)
                    {
                        interiorRimPointLight.intensity = Mathf.Lerp(1.6f, 4.2f, lungeCurve);
                    }
                    if (nearbyVanityLight != null)
                    {
                        nearbyVanityLight.intensity = (phaseTimer < 0.14f) ? baseVanityLightIntensity * 2.2f : 0.08f;
                    }

                    if (phaseTimer >= 0.34f)
                    {
                        // Corte abrupto a oscuridad + cristal totalmente empañado por el golpe desde dentro
                        if (spectrePrimaryMeshObj != null)
                        {
                            spectrePrimaryMeshObj.transform.localScale = Vector3.one;
                        }
                        currentBreathFogAmount = 0.96f;
                        currentApparitionAlpha = 0.15f;
                        TransitionToFadeOut();
                    }
                    break;

                case HauntingPhase.FadingOut:
                    phaseTimer += Time.deltaTime;
                    currentApparitionAlpha = Mathf.MoveTowards(currentApparitionAlpha, 0f, Time.deltaTime * 1.45f);
                    currentDelayedReflectionBlend = Mathf.MoveTowards(currentDelayedReflectionBlend, 0f, Time.deltaTime * 1.5f);

                    if (nearbyVanityLight != null)
                    {
                        nearbyVanityLight.intensity = Mathf.MoveTowards(nearbyVanityLight.intensity, baseVanityLightIntensity, Time.deltaTime * 2.2f);
                    }

                    if (currentApparitionAlpha <= 0.01f)
                    {
                        SetSpectreVisibilityAlpha(0f);
                        if (spectrePrimaryMeshObj != null) spectrePrimaryMeshObj.SetActive(false);
                        Transform backWall = interiorAlcoveRoot.transform.Find("MirrorAlcove_DeepBackdrop");
                        if (backWall != null) backWall.gameObject.SetActive(false);
                        if (underlyingPortraitCanvasRenderer != null) underlyingPortraitCanvasRenderer.enabled = true;

                        currentPhase = HauntingPhase.CooldownWithBreathTrace;
                        cooldownRemaining = Mathf.Min(config.cooldownSeconds, 12f);
                    }
                    break;

                case HauntingPhase.CooldownWithBreathTrace:
                    if (cooldownRemaining <= 0f || dist > 4.2f)
                    {
                        cooldownRemaining = 0f;
                        currentPhase = HauntingPhase.IdleWaiting;
                    }
                    break;
            }

            SetSpectreVisibilityAlpha(currentApparitionAlpha);
        }

        private void BeginAnomalyEncounter(EraVisual localEra)
        {
            visitEncounterCount++;
            journalRecordedThisEncounter = false;
            lungeTriggeredThisEncounter = false;
            wasLookedAtLastFrame = true;
            phaseTimer = 0f;

            if (spectrePrimaryMeshObj != null)
            {
                spectrePrimaryMeshObj.SetActive(true);
                spectrePrimaryMeshObj.transform.localScale = Vector3.one;
            }
            Transform backWall = interiorAlcoveRoot.transform.Find("MirrorAlcove_DeepBackdrop");
            if (backWall != null) backWall.gameObject.SetActive(true);

            // Si es un cuadro enmarcado, ocultar momentáneamente el lienzo plano para que el interior del marco se hunda en 3D
            if (underlyingPortraitCanvasRenderer != null)
            {
                underlyingPortraitCanvasRenderer.enabled = false;
            }

            bool useProfilePose = (visitEncounterCount % 2 == 0) || (localEra == EraVisual.Glory1929 && visitEncounterCount == 1);
            var chosenMaps = (useProfilePose && mapsProfile34 != null) ? mapsProfile34 : mapsFrontal;

            if (chosenMaps != null)
            {
                if (primaryMeshFilter != null) primaryMeshFilter.sharedMesh = chosenMaps.displacedReliefMesh;
                if (veilMeshFilter != null) veilMeshFilter.sharedMesh = chosenMaps.displacedReliefMesh;
                ApplyFigureMapsToMaterial(primarySpectreMat, chosenMaps, 0.068f, 0.034f, 1.55f);
                ApplyFigureMapsToMaterial(veilLayerMat, chosenMaps, 0.098f, 0.056f, 1.85f);
            }

            float targetDepthZ = (visitEncounterCount <= 1)
                ? config.initialDepthInsideMirror
                : Mathf.Lerp(config.initialDepthInsideMirror, config.closerVisitDepthInsideMirror, Mathf.Clamp01((visitEncounterCount - 1) * 0.5f));

            float figH = Mathf.Clamp(config.surfaceSizeMeters.y * 1.08f, 1.05f, 1.65f);
            float baseYOffset = -figH * 0.62f;
            float lateralOffset = (visitEncounterCount % 3 == 0) ? -0.09f : ((visitEncounterCount % 2 == 0) ? 0.07f : 0f);
            float yawOffset = useProfilePose ? -12f : 6f;

            if (spectrePrimaryMeshObj != null)
            {
                spectrePrimaryMeshObj.transform.localPosition = new Vector3(lateralOffset, baseYOffset, -targetDepthZ);
                spectrePrimaryMeshObj.transform.localRotation = Quaternion.Euler(0f, yawOffset, 0f);
            }

            if (FlashlightController.Instance != null)
            {
                FlashlightController.Instance.TriggerBriefAnomalyFlicker(0.85f);
            }

            OnMirrorApparitionEvent?.Invoke(this, false);

            if (config.reflectionDelayBehavior != MirrorReflectionDelayBehavior.None)
            {
                currentPhase = HauntingPhase.ReflectionDelayLag;
            }
            else
            {
                currentPhase = HauntingPhase.GradualManifestation;
            }
        }

        private void TriggerSuddenGlassLungeJumpscare()
        {
            lungeTriggeredThisEncounter = true;
            currentPhase = HauntingPhase.SuddenGlassLungeJumpscare;
            phaseTimer = 0f;

            // Cambiar a la pose Frontal mirando directamente a los ojos del jugador al abalanzarse contra el cristal
            if (mapsFrontal != null)
            {
                if (primaryMeshFilter != null) primaryMeshFilter.sharedMesh = mapsFrontal.displacedReliefMesh;
                if (veilMeshFilter != null) veilMeshFilter.sharedMesh = mapsFrontal.displacedReliefMesh;
                ApplyFigureMapsToMaterial(primarySpectreMat, mapsFrontal, 0.085f, 0.048f, 2.25f);
                ApplyFigureMapsToMaterial(veilLayerMat, mapsFrontal, 0.115f, 0.068f, 2.50f);
            }

            if (spectrePrimaryMeshObj != null)
            {
                lungeStartLocalPos = spectrePrimaryMeshObj.transform.localPosition;
                spectrePrimaryMeshObj.transform.localRotation = Quaternion.identity;
            }

            if (mirrorAudioSource != null && glassImpactJumpscareClip != null)
            {
                mirrorAudioSource.PlayOneShot(glassImpactJumpscareClip, 0.78f);
            }

            if (FlashlightController.Instance != null)
            {
                FlashlightController.Instance.TriggerBriefAnomalyFlicker(1.1f);
            }

            OnMirrorApparitionEvent?.Invoke(this, true);
        }

        private void ShiftSpectrePositionWhileUnwatched()
        {
            if (spectrePrimaryMeshObj == null) return;

            float figH = Mathf.Clamp(config.surfaceSizeMeters.y * 1.08f, 1.05f, 1.65f);
            float baseYOffset = -figH * 0.62f;

            Vector3 cur = spectrePrimaryMeshObj.transform.localPosition;
            float newX = Mathf.Clamp(-cur.x + UnityEngine.Random.Range(-0.08f, 0.08f), -0.15f, 0.15f);
            float closerZ = Mathf.Max(config.closerVisitDepthInsideMirror, Mathf.Abs(cur.z) - 0.11f);
            spectrePrimaryMeshObj.transform.localPosition = new Vector3(newX, baseYOffset, -closerZ);

            if (mapsFrontal != null && primaryMeshFilter != null && primaryMeshFilter.sharedMesh != mapsFrontal.displacedReliefMesh)
            {
                primaryMeshFilter.sharedMesh = mapsFrontal.displacedReliefMesh;
                if (veilMeshFilter != null) veilMeshFilter.sharedMesh = mapsFrontal.displacedReliefMesh;
                ApplyFigureMapsToMaterial(primarySpectreMat, mapsFrontal, 0.072f, 0.038f, 1.65f);
                ApplyFigureMapsToMaterial(veilLayerMat, mapsFrontal, 0.102f, 0.058f, 1.95f);
            }
        }

        private void TransitionToFadeOut()
        {
            currentPhase = HauntingPhase.FadingOut;
            phaseTimer = 0f;
            if (config.leaveBreathFogAndHandTrace)
            {
                currentBreathFogAmount = Mathf.Max(currentBreathFogAmount, 0.86f);
            }
        }

        private void SetSpectreVisibilityAlpha(float alpha)
        {
            if (primarySpectreMat != null && primarySpectreMat.HasProperty("_ApparitionAlpha"))
            {
                primarySpectreMat.SetFloat("_ApparitionAlpha", alpha);
            }
            if (veilLayerMat != null && veilLayerMat.HasProperty("_ApparitionAlpha"))
            {
                veilLayerMat.SetFloat("_ApparitionAlpha", alpha * 0.45f);
            }
            if (interiorRimPointLight != null && currentPhase != HauntingPhase.SuddenGlassLungeJumpscare)
            {
                interiorRimPointLight.intensity = alpha * 1.45f;
            }
            if (activeVolumetricGlassMat != null)
            {
                if (activeVolumetricGlassMat.HasProperty("_GlassOpacity"))
                {
                    bool isPortrait = (config.surfaceCategory == ReflectiveSurfaceCategory.FramedPortraitGlass);
                    bool isWindow = (config.surfaceCategory == ReflectiveSurfaceCategory.DarkWindowPane);
                    float restingOp = isPortrait ? 0.34f : (isWindow ? 0.76f : 0.88f);
                    float activeOp = 0.24f;
                    float glassOpacity = Mathf.Lerp(restingOp, activeOp, Mathf.Clamp01(alpha * 1.15f));
                    activeVolumetricGlassMat.SetFloat("_GlassOpacity", glassOpacity);
                }
                if (activeVolumetricGlassMat.HasProperty("_ReflectionDelayedBlend"))
                {
                    activeVolumetricGlassMat.SetFloat("_ReflectionDelayedBlend", currentDelayedReflectionBlend);
                }
                if (activeVolumetricGlassMat.HasProperty("_BreathFogAmount"))
                {
                    activeVolumetricGlassMat.SetFloat("_BreathFogAmount", currentBreathFogAmount);
                }
            }
        }

        private void UpdateShaderLightingAndEraUniforms(Camera playerCam, bool isRuins)
        {
            if (activeVolumetricGlassMat != null)
            {
                if (activeVolumetricGlassMat.HasProperty("_IsRuinsEra"))
                {
                    activeVolumetricGlassMat.SetFloat("_IsRuinsEra", isRuins ? 1f : 0f);
                }
                if (activeVolumetricGlassMat.HasProperty("_GlassTint"))
                {
                    Color glassTint = isRuins
                        ? new Color(0.64f, 0.72f, 0.76f, 1f)
                        : new Color(0.88f, 0.84f, 0.76f, 1f);
                    activeVolumetricGlassMat.SetColor("_GlassTint", glassTint);
                }
                if (activeVolumetricGlassMat.HasProperty("_FlickerPulse"))
                {
                    float pulse = (currentPhase == HauntingPhase.GradualManifestation || currentPhase == HauntingPhase.SuddenGlassLungeJumpscare)
                        ? Mathf.Lerp(0.70f, 1.15f, Mathf.PerlinNoise(Time.time * 14f, 0.3f))
                        : 1.0f;
                    activeVolumetricGlassMat.SetFloat("_FlickerPulse", pulse);
                }
            }

            Vector4 flPos = playerCam.transform.position;
            Vector4 flDir = playerCam.transform.forward;
            float flOn = 0f;
            float flIntensity = 1.45f;
            float flRange = 28f;
            float flCosHalf = 0.82f;

            if (FlashlightController.Instance != null &&
                FlashlightController.Instance.HasFlashlight &&
                FlashlightController.Instance.IsOn &&
                FlashlightController.Instance.Battery > 0f)
            {
                Transform aim = FlashlightController.Instance.AimTransform;
                flPos = aim.position;
                flDir = aim.forward;
                flOn = 1f;
            }
            else if (nearbyVanityLight != null && nearbyVanityLight.enabled)
            {
                flPos = nearbyVanityLight.transform.position;
                flDir = (interiorAlcoveRoot.transform.position - nearbyVanityLight.transform.position).normalized;
                flOn = 0.65f;
                flCosHalf = 0.25f;
            }

            Color eraTint = isRuins
                ? new Color(0.76f, 0.85f, 0.94f, 1f)
                : new Color(0.95f, 0.89f, 0.80f, 1f);
            Color eraRim = isRuins
                ? new Color(0.45f, 0.74f, 0.98f, 1f)
                : new Color(0.94f, 0.78f, 0.52f, 1f);

            UpdateSpectreMatLightParams(primarySpectreMat, eraTint, eraRim, flPos, flDir, new Vector4(flCosHalf, flRange, flIntensity, flOn));
            UpdateSpectreMatLightParams(veilLayerMat, eraTint, eraRim, flPos, flDir, new Vector4(flCosHalf, flRange, flIntensity, flOn));
        }

        private static void UpdateSpectreMatLightParams(
            Material mat,
            Color tint,
            Color rim,
            Vector4 flPos,
            Vector4 flDir,
            Vector4 flParams)
        {
            if (mat == null) return;
            if (mat.HasProperty("_TintColor")) mat.SetColor("_TintColor", tint);
            if (mat.HasProperty("_RimColor")) mat.SetColor("_RimColor", rim);
            if (mat.HasProperty("_FlashlightWorldPos")) mat.SetVector("_FlashlightWorldPos", flPos);
            if (mat.HasProperty("_FlashlightWorldDir")) mat.SetVector("_FlashlightWorldDir", flDir);
            if (mat.HasProperty("_FlashlightParams")) mat.SetVector("_FlashlightParams", flParams);
        }

        // =========================================================================================
        // 3. CÁMARA DE REFLEXIÓN PLANAR REAL + SILUETA DEL JUGADOR + RETRASO DEL REFLEJO
        // =========================================================================================

        private void EnsureReflectionResourcesReady()
        {
            if (liveReflectionRT == null)
            {
                liveReflectionRT = new RenderTexture(384, 384, 16, RenderTextureFormat.ARGB32)
                {
                    name = "RT_MirrorLive_" + config.mirrorId,
                    useMipMap = false,
                    autoGenerateMips = false
                };
                liveReflectionRT.Create();
            }

            if (delayedRingRTs == null || delayedRingRTs.Length != DelayRingFrames)
            {
                delayedRingRTs = new RenderTexture[DelayRingFrames];
                for (int i = 0; i < DelayRingFrames; i++)
                {
                    delayedRingRTs[i] = new RenderTexture(384, 384, 0, RenderTextureFormat.ARGB32)
                    {
                        name = "RT_MirrorDelayed_" + config.mirrorId + "_" + i,
                        useMipMap = false,
                        autoGenerateMips = false
                    };
                    delayedRingRTs[i].Create();
                }
            }

            if (planarReflectionCam == null)
            {
                GameObject camObj = new GameObject("MirrorPlanarReflectionCamera_" + config.mirrorId);
                camObj.transform.SetParent(interiorAlcoveRoot.transform, false);
                planarReflectionCam = camObj.AddComponent<Camera>();
                planarReflectionCam.enabled = false;
                planarReflectionCam.targetTexture = liveReflectionRT;
                planarReflectionCam.fieldOfView = 54f;
                planarReflectionCam.nearClipPlane = 0.15f;
                planarReflectionCam.farClipPlane = 16.0f;
                planarReflectionCam.clearFlags = CameraClearFlags.SolidColor;
                planarReflectionCam.backgroundColor = new Color(0.04f, 0.04f, 0.05f, 1f);
            }

            EnsureLocalPlayerSelfReflectionAvatar();
        }

        private static void EnsureLocalPlayerSelfReflectionAvatar()
        {
            if (sharedLocalPlayerSelfReflectionAvatar != null) return;

            sharedLocalPlayerSelfReflectionAvatar = new GameObject("LocalPlayer_MirrorSelfReflectionBody");
            Shader litShader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            Material bodyMat = new Material(litShader)
            {
                color = new Color(0.14f, 0.13f, 0.15f, 1f)
            };
            Material coatMat = new Material(litShader)
            {
                color = new Color(0.22f, 0.19f, 0.17f, 1f)
            };

            GameObject torso = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            torso.name = "SelfRefl_Torso";
            torso.transform.SetParent(sharedLocalPlayerSelfReflectionAvatar.transform, false);
            torso.transform.localPosition = new Vector3(0f, 1.15f, 0f);
            torso.transform.localScale = new Vector3(0.36f, 0.44f, 0.22f);
            Destroy(torso.GetComponent<Collider>());
            torso.GetComponent<Renderer>().sharedMaterial = coatMat;

            GameObject shoulders = GameObject.CreatePrimitive(PrimitiveType.Cube);
            shoulders.name = "SelfRefl_Shoulders";
            shoulders.transform.SetParent(sharedLocalPlayerSelfReflectionAvatar.transform, false);
            shoulders.transform.localPosition = new Vector3(0f, 1.40f, 0f);
            shoulders.transform.localScale = new Vector3(0.45f, 0.10f, 0.24f);
            Destroy(shoulders.GetComponent<Collider>());
            shoulders.GetComponent<Renderer>().sharedMaterial = coatMat;

            GameObject head = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            head.name = "SelfRefl_Head";
            head.transform.SetParent(sharedLocalPlayerSelfReflectionAvatar.transform, false);
            head.transform.localPosition = new Vector3(0f, 1.64f, 0f);
            head.transform.localScale = new Vector3(0.21f, 0.24f, 0.22f);
            Destroy(head.GetComponent<Collider>());
            head.GetComponent<Renderer>().sharedMaterial = bodyMat;

            sharedLocalPlayerSelfReflectionAvatar.SetActive(false);
        }

        private void UpdatePlanarReflectionCamera(Camera playerCam, Vector3 planePos, Vector3 planeNormal)
        {
            if (planarReflectionCam == null || liveReflectionRT == null) return;

            if (Time.unscaledTime < nextReflectionCaptureTime) return;
            nextReflectionCaptureTime = Time.unscaledTime + 0.033f;

            Vector3 camPos = playerCam.transform.position;
            float distToPlane = Vector3.Dot(camPos - planePos, planeNormal);
            Vector3 reflectedPos = camPos - 2f * distToPlane * planeNormal;

            Vector3 reflForward = Vector3.Reflect(playerCam.transform.forward, planeNormal);
            Vector3 reflUp = Vector3.Reflect(playerCam.transform.up, planeNormal);

            planarReflectionCam.transform.position = reflectedPos;
            planarReflectionCam.transform.rotation = Quaternion.LookRotation(reflForward, reflUp);
            planarReflectionCam.nearClipPlane = Mathf.Max(0.15f, distToPlane * 0.72f);

            Transform playerTr = GetLocalPlayerTransform(playerCam.transform);
            if (sharedLocalPlayerSelfReflectionAvatar != null && playerTr != null)
            {
                sharedLocalPlayerSelfReflectionAvatar.transform.position = new Vector3(playerCam.transform.position.x, playerTr.position.y, playerCam.transform.position.z);
                Vector3 flatFwd = Vector3.ProjectOnPlane(playerCam.transform.forward, Vector3.up);
                if (flatFwd.sqrMagnitude > 0.001f)
                {
                    sharedLocalPlayerSelfReflectionAvatar.transform.rotation = Quaternion.LookRotation(flatFwd.normalized, Vector3.up);
                }
                sharedLocalPlayerSelfReflectionAvatar.SetActive(true);
            }

            bool prevSpectreState = spectrePrimaryMeshObj != null && spectrePrimaryMeshObj.activeSelf;
            if (spectrePrimaryMeshObj != null) spectrePrimaryMeshObj.SetActive(false);
            if (mirrorGlassRenderer != null) mirrorGlassRenderer.enabled = false;

            planarReflectionCam.Render();

            if (mirrorGlassRenderer != null) mirrorGlassRenderer.enabled = true;
            if (spectrePrimaryMeshObj != null) spectrePrimaryMeshObj.SetActive(prevSpectreState);
            if (sharedLocalPlayerSelfReflectionAvatar != null) sharedLocalPlayerSelfReflectionAvatar.SetActive(false);

            if (delayedRingRTs != null && delayedRingRTs.Length > 0)
            {
                int delayedReadIndex = (delayWriteIndex + 1) % delayedRingRTs.Length;
                Graphics.Blit(liveReflectionRT, delayedRingRTs[delayWriteIndex]);
                delayWriteIndex = (delayWriteIndex + 1) % delayedRingRTs.Length;

                if (activeVolumetricGlassMat != null)
                {
                    if (activeVolumetricGlassMat.HasProperty("_ReflectionTex"))
                    {
                        activeVolumetricGlassMat.SetTexture("_ReflectionTex", liveReflectionRT);
                    }
                    if (activeVolumetricGlassMat.HasProperty("_DelayedReflectionTex"))
                    {
                        activeVolumetricGlassMat.SetTexture("_DelayedReflectionTex", delayedRingRTs[delayedReadIndex]);
                    }
                }
            }
        }

        private void ReleaseReflectionResources()
        {
            if (liveReflectionRT != null)
            {
                liveReflectionRT.Release();
                Destroy(liveReflectionRT);
                liveReflectionRT = null;
            }

            if (delayedRingRTs != null)
            {
                for (int i = 0; i < delayedRingRTs.Length; i++)
                {
                    if (delayedRingRTs[i] != null)
                    {
                        delayedRingRTs[i].Release();
                        Destroy(delayedRingRTs[i]);
                    }
                }
                delayedRingRTs = null;
            }
        }

        // =========================================================================================
        // 4. REGISTRO EN EL DIARIO COMPARTIDO Y AUDIO PROCEDURAL (SUSURRO + IMPACTO JUMPSCARE)
        // =========================================================================================

        private static bool IsVisibleInEra(AnomalyAsymmetricVisibility vis, EraVisual localEra)
        {
            switch (vis)
            {
                case AnomalyAsymmetricVisibility.Only1929:
                    return localEra == EraVisual.Glory1929;
                case AnomalyAsymmetricVisibility.OnlyRuins:
                    return localEra == EraVisual.Ruins;
                default:
                    return true;
            }
        }

        private void RecordMirrorEncounterInSharedJournal(EraVisual localEra)
        {
            bool is1929 = (localEra == EraVisual.Glory1929);
            string toast = is1929 ? config.toast1929 : config.toastRuins;

            if (NightManager.Instance != null && !string.IsNullOrEmpty(toast))
            {
                string prefix = is1929 ? "[Reflejo 1929]" : "[Reflejo Ruinas]";
                NightManager.Instance.ShowToast($"{prefix} {toast}", 4.6f);
            }

            if (SharedEvidenceJournalManager.Instance == null) return;

            string witness = is1929 ? "Daniela / Julián Vesper (1929)" : "Mateo / Valeria Bell (Ruinas)";
            string eraKey = is1929 ? "1929" : "ruins";
            string entryId = $"mirror_haunt_{config.mirrorId}_{eraKey}";
            string detail = is1929 ? config.journalEntry1929 : config.journalEntryRuins;

            string body =
                $"<b>ANOMALÍA EN SUPERFICIE REFLECTANTE — {config.zoneName.ToUpperInvariant()}</b>\n\n" +
                $"• <b>Testigo:</b> {witness} {detail}\n\n" +
                $"• <b>Rastro Físico:</b> Tras desvanecerse la figura velada, el vidrio conservó un rastro de vaho húmedo desde el interior.\n\n" +
                $"• <b>Comunicación Cooperativa:</b> Pregunta por voz a tu compañero si en su época también vio la figura dentro de este cristal o cuadro.";

            EraVisibilityMode visMode = is1929 ? EraVisibilityMode.Only1929 : EraVisibilityMode.OnlyRuins;
            if (config.eraVisibility == AnomalyAsymmetricVisibility.Both)
            {
                visMode = EraVisibilityMode.Both;
            }

            SharedEvidenceJournalManager.Instance.RecordClueOrDocument(
                entryId: entryId,
                title: $"{config.journalTitle} ({(is1929 ? "1929" : "Ruinas")})",
                subtitle: $"{config.zoneName} · Testigo: {witness}",
                bodyContent: body,
                category: JournalTabCategory.PuzzleClues,
                visibilityRule: visMode);
        }

        private static Texture2D GenerateAgedMirrorGrimeAndFogTexture(int w, int h)
        {
            Texture2D tex = new Texture2D(w, h, TextureFormat.RGBA32, true, true)
            {
                name = "Tex_ProceduralMirrorGrimeAndFog",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };

            Color32[] pixels = new Color32[w * h];

            for (int y = 0; y < h; y++)
            {
                float v = (float)y / (h - 1);
                for (int x = 0; x < w; x++)
                {
                    float u = (float)x / (w - 1);

                    float edgeDist = Vector2.Distance(new Vector2(u, v), new Vector2(0.5f, 0.5f)) * 1.9f;
                    float n1 = Mathf.PerlinNoise(u * 4.5f + 1.3f, v * 4.5f + 2.7f);
                    float n2 = Mathf.PerlinNoise(u * 14f + 5.1f, v * 14f + 8.4f) * 0.45f;
                    float grime = Mathf.Clamp01((n1 * 0.65f + n2) * Mathf.Lerp(0.35f, 1.25f, Mathf.Clamp01(edgeDist)));

                    float crackDiag1 = Mathf.Abs((u - 0.18f) * 1.35f + (v - 0.72f) + (n2 - 0.22f) * 0.18f);
                    float crackDiag2 = Mathf.Abs((u - 0.82f) * 1.15f - (v - 0.24f) + (n2 - 0.22f) * 0.16f);
                    float crack = 0f;
                    if (crackDiag1 < 0.016f && u < 0.48f && v > 0.42f)
                    {
                        crack = Mathf.Clamp01(1f - crackDiag1 / 0.016f);
                    }
                    if (crackDiag2 < 0.014f && u > 0.54f && v < 0.52f)
                    {
                        crack = Mathf.Max(crack, Mathf.Clamp01(1f - crackDiag2 / 0.014f));
                    }

                    float warp = Mathf.Clamp01(0.5f + (Mathf.PerlinNoise(u * 7.2f, v * 7.2f) - 0.5f) * 0.65f + crack * 0.25f);

                    float breathOval = 1f - Mathf.Clamp01(Vector2.Distance(new Vector2(u, v), new Vector2(0.50f, 0.54f)) / 0.38f);
                    breathOval = Mathf.SmoothStep(0f, 1f, breathOval);

                    float fingerStreak = 0f;
                    if (u > 0.39f && u < 0.59f && v > 0.34f && v < 0.64f)
                    {
                        float streakWave = Mathf.Sin((u - 0.39f) * 95f + n2 * 2.2f);
                        if (streakWave > 0.25f)
                        {
                            fingerStreak = (streakWave - 0.25f) * 0.55f * Mathf.Sin(((v - 0.34f) / 0.30f) * Mathf.PI);
                        }
                    }

                    float breathTrace = Mathf.Clamp01(breathOval * (0.75f + n1 * 0.35f) - fingerStreak);

                    pixels[y * w + x] = new Color32(
                        (byte)Mathf.RoundToInt(grime * 255f),
                        (byte)Mathf.RoundToInt(Mathf.Clamp01(0.5f + crack * 0.5f) * 255f),
                        (byte)Mathf.RoundToInt(warp * 255f),
                        (byte)Mathf.RoundToInt(breathTrace * 255f));
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply(true, false);
            return tex;
        }

        private void SetupAudio()
        {
            mirrorAudioSource = gameObject.GetComponent<AudioSource>();
            if (mirrorAudioSource == null)
            {
                mirrorAudioSource = gameObject.AddComponent<AudioSource>();
            }
            mirrorAudioSource.spatialBlend = 1.0f;
            mirrorAudioSource.minDistance = 1.2f;
            mirrorAudioSource.maxDistance = 10.5f;
            mirrorAudioSource.rolloffMode = AudioRolloffMode.Logarithmic;
            mirrorAudioSource.playOnAwake = false;

            subtleGlassWhisperClip = BuildSubtleMirrorResonanceClip();
            glassImpactJumpscareClip = BuildGlassLungeImpactStingerClip();
        }

        private static AudioClip BuildSubtleMirrorResonanceClip()
        {
            int sampleRate = 22050;
            float duration = 2.4f;
            int totalSamples = Mathf.RoundToInt(sampleRate * duration);
            float[] data = new float[totalSamples];

            for (int i = 0; i < totalSamples; i++)
            {
                float t = (float)i / sampleRate;
                float norm = (float)i / totalSamples;
                float env = Mathf.Sin(norm * Mathf.PI) * Mathf.Exp(-1.35f * norm);

                float glassRing = Mathf.Sin(2f * Mathf.PI * 329.63f * t) * 0.28f
                                + Mathf.Sin(2f * Mathf.PI * 493.88f * t * 0.996f) * 0.18f
                                + Mathf.Sin(2f * Mathf.PI * 164.81f * t) * 0.25f;
                float breathNoise = (Mathf.PerlinNoise(t * 140f, 2.3f) * 2f - 1f) * 0.16f * Mathf.Sin(Mathf.Clamp01(norm * 2f) * Mathf.PI);

                data[i] = (glassRing + breathNoise) * env * 0.38f;
            }

            AudioClip clip = AudioClip.Create("Sfx_VolumetricMirror_Whisper", totalSamples, 1, sampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }

        /// <summary>
        /// Sintetiza el impacto seco contra el cristal + acorde disonante de cuerdas/azogue para el abalanzamiento (jumpscare).
        /// </summary>
        private static AudioClip BuildGlassLungeImpactStingerClip()
        {
            int sampleRate = 22050;
            float duration = 1.35f;
            int totalSamples = Mathf.RoundToInt(sampleRate * duration);
            float[] data = new float[totalSamples];

            for (int i = 0; i < totalSamples; i++)
            {
                float t = (float)i / sampleRate;
                // Golpe grave de palma contra cristal en los primeros 90 ms
                float thudEnv = Mathf.Exp(-t * 28f);
                float subThud = Mathf.Sin(2f * Mathf.PI * Mathf.Lerp(135f, 48f, Mathf.Clamp01(t * 10f)) * t) * thudEnv * 0.65f;

                // Crujido agudo de cristal vibrando en su marco
                float glassRattleEnv = Mathf.Exp(-t * 11f);
                float rattle = (Mathf.Sin(2f * Mathf.PI * 1180f * t) * 0.25f +
                                Mathf.Sin(2f * Mathf.PI * 1740f * t) * 0.18f +
                                (Mathf.PerlinNoise(t * 950f, 4.1f) * 2f - 1f) * 0.35f) * glassRattleEnv;

                // Acorde de terror psicológico (tritono Mi - Sib + segunda menor Fa)
                float chordEnv = Mathf.Clamp01(t / 0.02f) * Mathf.Exp(-t * 2.8f);
                float chord = (Mathf.Sin(2f * Mathf.PI * 329.63f * t) * 0.24f +
                               Mathf.Sin(2f * Mathf.PI * 349.23f * t) * 0.24f +
                               Mathf.Sin(2f * Mathf.PI * 466.16f * t) * 0.24f) * chordEnv;

                data[i] = Mathf.Clamp((subThud + rattle * 0.55f + chord * 0.65f) * 0.78f, -0.95f, 0.95f);
            }

            AudioClip clip = AudioClip.Create("Sfx_VolumetricGlass_LungeImpact", totalSamples, 1, sampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }

        private static Light FindNearestPointOrSpotLight(Vector3 pos, float maxRadius)
        {
            Light[] lights = FindObjectsByType<Light>(FindObjectsSortMode.None);
            Light best = null;
            float bestDist = maxRadius;

            for (int i = 0; i < lights.Length; i++)
            {
                Light l = lights[i];
                if (l == null || !l.enabled || l.type == LightType.Directional) continue;
                if (l.name.Contains("Flashlight") || l.name.Contains("RemotePlayer") || l.name.Contains("MirrorInterior")) continue;
                float d = Vector3.Distance(pos, l.transform.position);
                if (d < bestDist)
                {
                    bestDist = d;
                    best = l;
                }
            }
            return best;
        }

        private static Transform GetLocalPlayerTransform(Transform fallbackCam)
        {
            if (NetworkCoopPlayer.LocalPlayer != null) return NetworkCoopPlayer.LocalPlayer.transform;
            PlayerMovement pm = FindFirstObjectByType<PlayerMovement>();
            return pm != null ? pm.transform : fallbackCam;
        }
    }
}
