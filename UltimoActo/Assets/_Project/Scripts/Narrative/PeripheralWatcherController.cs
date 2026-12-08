using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using UltimoActo.Core;
using UltimoActo.Interaction;
using UltimoActo.Network;
using UltimoActo.Player;
using UltimoActo.UI;

namespace UltimoActo.Narrative
{
    /// <summary>
    /// PARTE 2 (Paso C) — IMAGEN Y: LA PRESENCIA QUE NOS OBSERVA POR DETRÁS / EN EL BORDE DE LA VISIÓN
    /// (Concept_Terror_Marioneta_Rota):
    /// 1) Aparición:
    ///    - Se genera en un punto fuera del campo de visión directo (por detrás o a un lado, dot <= 0.25),
    ///      a distancia media-larga (6–14 m) y en lugares con línea de visión libre pero poca luz.
    ///    - PASO C: Configurado inicialmente en UN pasillo de prueba (Zona 5 — Pasillo Principal y su cruce
    ///      con Zona 10 — Pasillo de los Retratos) para validarlo antes de extenderlo al resto de zonas en el Paso E.
    ///    - Solo se percibe de refilón (visión periférica). Si el jugador se gira y la mira de frente durante
    ///      más de ~0,3 s, desaparece (se funde, parpadea con glitch de articulaciones o ya no está) o reaparece
    ///      más lejos en la siguiente esquina/giro.
    ///    - Si el jugador avanza hacia ella (< 5.8 m), retrocede hacia la sombra o se desvanece antes de que se
    ///      pueda alcanzar (mantiene distancia mínima, sin colisión ni interacción).
    ///    - Variantes de un encuentro a otro: inmóvil al fondo en puntas (Frontal), de espaldas con el cuello roto
    ///      girado (BackBrokenNeck), más cerca de una luz débil, o asomando medio cuerpo tras el marco de una puerta.
    /// 2) Aspecto (NO plano):
    ///    - Misma técnica volumétrica que la Parte 1: malla 3D subdividida (48x80) con desplazamiento físico de vértices
    ///      en Z + capa secundaria de relieve + shader HLSL (VolumetricReliefSpectre) con Parallax Occlusion Mapping,
    ///      mapa de normales tangenciales, Rim Light / Fresnel, niebla y oclusión ambiental en las grietas de porcelana.
    ///    - En Ruinas: más degradada, cenicienta y con motas de polvo/distorsión; en 1929: más elegante, fría y de porcelana pálida.
    ///    - Nunca bien iluminada; el haz de la linterna la revela con volumen un instante antes de que se desvanezca.
    /// 3) Reglas de justicia:
    ///    - No daña ni mata (su función es tensión psicológica constante).
    ///    - NO aparece mientras el jugador lee un documento (DocumentUI), mira el Diario ([J]), usa el mapa ampliado
    ///      ni mientras resuelve un puzle de cerca.
    /// 4) Cooperativo asimétrico:
    ///    - Se evalúa localmente por jugador (un jugador puede verla a su espalda y el otro no, de modo que cuando
    ///      avisa por voz y el compañero se gira ya no está), o con aparición coordinada en momentos clave.
    /// </summary>
    public class PeripheralWatcherController : MonoBehaviour
    {
        public static PeripheralWatcherController Instance { get; private set; }

        /// <summary>
        /// Evento para que TensionDirector (Parte 3 — Paso D) sincronice el silencio previo,
        /// los pasos en puntas detrás del jugador y el dron grave cuando la presencia está observando.
        /// </summary>
        public static event Action<Vector3, bool> OnWatcherStateChanged;

        public enum WatcherEncounterVariant
        {
            DistantCorridorEnPointe = 0,     // Al fondo del pasillo en puntas (Frontal)
            BackTurnedBrokenNeck = 1,        // De espaldas con el cuello roto girado mirándote
            PeekingFromDoorwayEdge = 2,      // Asomando medio cuerpo e inclinada tras el marco de una puerta lateral
            UnderWeakSconceSilhouette = 3    // Silueta a contraluz bajo un aplique tenue
        }

        [Serializable]
        public class WatcherVantageNode
        {
            public string nodeId;
            public string zoneName;
            public int minNightIndex;
            public Vector3 worldPosition;
            public WatcherEncounterVariant preferredVariant;
            [Tooltip("Si asoma tras una puerta o esquina, dirección lateral hacia donde se oculta al ser descubierta")]
            public Vector3 doorwayHideOffset;
            public Vector3 relocateNextCornerPosition;
        }

        [Header("Parámetros de Aparición y Justicia")]
        [SerializeField] private float minSpawnDistance = 6.2f;
        [SerializeField] private float maxSpawnDistance = 14.0f;
        [SerializeField] private float minSafeRetreatDistance = 5.4f;
        [Tooltip("Tiempo máximo (~0.32 s) que soporta ser mirada de frente antes de desvanecerse o saltar al siguiente giro")]
        [SerializeField] private float maxDirectLookSeconds = 0.32f;
        [SerializeField] private float directLookDotThreshold = 0.80f;
        [SerializeField] private float peripheralDotMin = 0.22f;
        [SerializeField] private float cooldownBetweenSightings = 14.0f;

        private readonly List<WatcherVantageNode> vantageNodes = new List<WatcherVantageNode>();

        // Malla 3D con desplazamiento real y materiales volumétricos (Imagen Y: Marioneta Rota)
        private GameObject watcherRootObj;
        private GameObject primaryBodyMeshObj;
        private GameObject secondaryDepthLayerObj;
        private MeshFilter primaryMeshFilter;
        private MeshFilter secondaryMeshFilter;
        private Material primaryWatcherMat;
        private Material secondaryWatcherMat;
        private Light backSilhouetteRimLight;

        private HorrorConceptTextureProcessor.ProcessedHorrorFigureMaps mapsMarionetteFrontal;
        private HorrorConceptTextureProcessor.ProcessedHorrorFigureMaps mapsMarionetteBack;

        // Estado actual de la presencia
        private enum WatcherState
        {
            HiddenWaiting = 0,
            StalkingInPeriphery = 1,
            RetreatingOrRelocating = 2,
            VanishingGlitch = 3,
            Cooldown = 4
        }

        private WatcherState currentState = WatcherState.HiddenWaiting;
        private WatcherVantageNode activeNode;
        private WatcherEncounterVariant activeVariant;
        private float stateTimer;
        private float directLookTimer;
        private float cooldownTimer = 3.5f;
        private float currentAlpha;
        private int encounterCounter;
        private bool relocatedOnceThisEncounter;
        private bool journalRecordedThisEncounter;
        private Vector3 currentAnchorWorldPos;
        private float currentBodyTiltZ;

        private AudioSource watcherAudioSource;
        private AudioClip pointeStepAndJointClickClip;
        private AudioClip vanishBreathRustleClip;
        private AudioClip creepyShortLaughClip;

        public bool IsCurrentlyStalking => currentState == WatcherState.StalkingInPeriphery || currentState == WatcherState.VanishingGlitch;
        public Vector3 CurrentWatcherWorldPosition => watcherRootObj != null ? watcherRootObj.transform.position : Vector3.zero;

        // =========================================================================================
        // ARRANQUE AUTOMÁTICO DEL PASILLO DE PRUEBA (PASO C: PASILLO PRINCIPAL ZONA 5 Y ZONA 10)
        // =========================================================================================

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void AutoBootstrapWatcher()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
            TryInstallInActiveScene(SceneManager.GetActiveScene());
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            TryInstallInActiveScene(scene);
        }

        public static void TryInstallInActiveScene(Scene scene)
        {
            if (scene.name == "MainMenu") return;
            if (Instance != null) return;

            GameObject go = new GameObject("PeripheralWatcherController_ImagenY");
            Instance = go.AddComponent<PeripheralWatcherController>();
        }

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            Instance = this;
        }

        private void Start()
        {
            BuildTestCorridorVantageNodes();
            BuildVolumetricWatcherGeometry();
            SetupWatcherAudio();
            Debug.Log("[PeripheralWatcherController] Paso C activo en el pasillo de prueba (Zona 5 — Pasillo Principal y Zona 10 — Pasillo de los Retratos).");
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        // =========================================================================================
        // 1. NODOS DEL PASILLO DE PRUEBA (PASO C: ZONA 5 PASILLO PRINCIPAL + ZONA 10 RETRATOS)
        // =========================================================================================

        private void BuildTestCorridorVantageNodes()
        {
            vantageNodes.Clear();
            float hallY = 2.4f;

            // Nodos a lo largo del Pasillo Principal (Zona 5: X = -4..+4, Z = 32..78) y su cruce con el Pasillo de los Retratos (Zona 10)
            // Cada nodo incluye un punto de reubicación en el siguiente giro/esquina para cuando el jugador la mira y parpadea
            vantageNodes.Add(new WatcherVantageNode
            {
                nodeId = "z5_hall_south_arch",
                zoneName = "Zona 5 — Pasillo Principal (Arco Sur hacia el Vestíbulo)",
                minNightIndex = 0,
                worldPosition = new Vector3(0.2f, hallY, 34.2f),
                preferredVariant = WatcherEncounterVariant.DistantCorridorEnPointe,
                doorwayHideOffset = new Vector3(-2.4f, 0f, -1.5f),
                relocateNextCornerPosition = new Vector3(-2.85f, hallY, 47.6f)
            });

            vantageNodes.Add(new WatcherVantageNode
            {
                nodeId = "z5_hall_ServiceDoor_west",
                zoneName = "Zona 5 — Pasillo Principal (Umbral del Atajo Oeste)",
                minNightIndex = 0,
                worldPosition = new Vector3(-3.15f, hallY, 40.2f),
                preferredVariant = WatcherEncounterVariant.PeekingFromDoorwayEdge,
                doorwayHideOffset = new Vector3(-1.35f, 0f, 0f),
                relocateNextCornerPosition = new Vector3(2.95f, hallY, 44.2f)
            });

            vantageNodes.Add(new WatcherVantageNode
            {
                nodeId = "z5_hall_vanityDoor_east",
                zoneName = "Zona 5 — Pasillo Principal (Entrada a Tocadores)",
                minNightIndex = 0,
                worldPosition = new Vector3(3.10f, hallY, 44.1f),
                preferredVariant = WatcherEncounterVariant.PeekingFromDoorwayEdge,
                doorwayHideOffset = new Vector3(1.35f, 0f, 0f),
                relocateNextCornerPosition = new Vector3(-0.3f, hallY, 54.5f)
            });

            vantageNodes.Add(new WatcherVantageNode
            {
                nodeId = "z5_hall_portraits_doubleDoor",
                zoneName = "Zona 5 — Pasillo Principal (Cruce con Pasillo de los Retratos)",
                minNightIndex = 0,
                worldPosition = new Vector3(-3.05f, hallY, 48.0f),
                preferredVariant = WatcherEncounterVariant.BackTurnedBrokenNeck,
                doorwayHideOffset = new Vector3(-2.2f, 0f, 0f),
                relocateNextCornerPosition = new Vector3(-11.5f, hallY, 48.0f)
            });

            vantageNodes.Add(new WatcherVantageNode
            {
                nodeId = "z5_hall_mid_shadows",
                zoneName = "Zona 5 — Pasillo Principal (Tramo Central en Penumbra)",
                minNightIndex = 0,
                worldPosition = new Vector3(0.45f, hallY, 58.5f),
                preferredVariant = WatcherEncounterVariant.UnderWeakSconceSilhouette,
                doorwayHideOffset = new Vector3(-2.8f, 0f, 3.5f),
                relocateNextCornerPosition = new Vector3(-0.2f, hallY, 71.0f)
            });

            vantageNodes.Add(new WatcherVantageNode
            {
                nodeId = "z5_hall_north_theatreGate",
                zoneName = "Zona 5 — Pasillo Principal (Fondo Norte ante las Puertas del Gran Teatro)",
                minNightIndex = 0,
                worldPosition = new Vector3(-0.35f, hallY, 73.5f),
                preferredVariant = WatcherEncounterVariant.BackTurnedBrokenNeck,
                doorwayHideOffset = new Vector3(-2.6f, 0f, 1.5f),
                relocateNextCornerPosition = new Vector3(-3.1f, hallY, 56.2f)
            });

            vantageNodes.Add(new WatcherVantageNode
            {
                nodeId = "z10_portraits_connector_corner",
                zoneName = "Zona 10 — Pasillo de los Retratos (Esquina del Conector)",
                minNightIndex = 0,
                worldPosition = new Vector3(-14.8f, hallY, 48.0f),
                preferredVariant = WatcherEncounterVariant.PeekingFromDoorwayEdge,
                doorwayHideOffset = new Vector3(-2.4f, 0f, -2.2f),
                relocateNextCornerPosition = new Vector3(-17.5f, hallY, 38.5f)
            });

            vantageNodes.Add(new WatcherVantageNode
            {
                nodeId = "z10_portraits_gallery_end",
                zoneName = "Zona 10 — Pasillo de los Retratos (Fondo de las Prima Donnas)",
                minNightIndex = 0,
                worldPosition = new Vector3(-17.5f, hallY, 40.5f),
                preferredVariant = WatcherEncounterVariant.DistantCorridorEnPointe,
                doorwayHideOffset = new Vector3(0f, 0f, -3.0f),
                relocateNextCornerPosition = new Vector3(-9.5f, hallY, 48.0f)
            });

            // =====================================================================================
            // EXTENSIÓN PASO E — NODOS DE ACECHO PERIFÉRICO PARA NOCHES I A VIII (12 SECCIONES)
            // =====================================================================================
            float roofY = 7.70f;
            float subY = -3.20f;

            // Noche I — Vestíbulo de Recepción (Zona 4) y Corredor de Taquillas (Zona 13)
            vantageNodes.Add(new WatcherVantageNode
            {
                nodeId = "z4_vestibule_covered_sofa_corner",
                zoneName = "Zona 4 — Vestíbulo de Recepción (Rincón del Sofá Cubierto)",
                minNightIndex = 0,
                worldPosition = new Vector3(8.2f, hallY, 27.5f),
                preferredVariant = WatcherEncounterVariant.UnderWeakSconceSilhouette,
                doorwayHideOffset = new Vector3(2.2f, 0f, 1.8f),
                relocateNextCornerPosition = new Vector3(0.2f, hallY, 34.2f)
            });

            vantageNodes.Add(new WatcherVantageNode
            {
                nodeId = "z13_lockers_north_aisle",
                zoneName = "Zona 13 — Sala de Taquillas Personales (Fondo Norte)",
                minNightIndex = 0,
                worldPosition = new Vector3(33.0f, hallY, 33.8f),
                preferredVariant = WatcherEncounterVariant.BackTurnedBrokenNeck,
                doorwayHideOffset = new Vector3(2.4f, 0f, 0f),
                relocateNextCornerPosition = new Vector3(33.0f, hallY, 15.2f)
            });

            // Noche II — Aula Principal de Ballet (Zona 16), Pasillo de Servicio (Zona 20) y Enfermería/Memorial (Zonas 43/44)
            vantageNodes.Add(new WatcherVantageNode
            {
                nodeId = "z16_ballet_studio_piano_corner",
                zoneName = "Zona 16 — Aula Principal de Ballet (Esquina del Piano Vertical)",
                minNightIndex = 1,
                worldPosition = new Vector3(-6.2f, hallY, 64.2f),
                preferredVariant = WatcherEncounterVariant.DistantCorridorEnPointe,
                doorwayHideOffset = new Vector3(-2.5f, 0f, 2.5f),
                relocateNextCornerPosition = new Vector3(-22.5f, hallY, 54.0f)
            });

            vantageNodes.Add(new WatcherVantageNode
            {
                nodeId = "z20_service_corridor_north",
                zoneName = "Zona 20 — Pasillo de Servicio (Tramo Técnico Norte)",
                minNightIndex = 1,
                worldPosition = new Vector3(-8.0f, hallY, 76.5f),
                preferredVariant = WatcherEncounterVariant.PeekingFromDoorwayEdge,
                doorwayHideOffset = new Vector3(-2.2f, 0f, 0f),
                relocateNextCornerPosition = new Vector3(-18.5f, hallY, 74.5f)
            });

            vantageNodes.Add(new WatcherVantageNode
            {
                nodeId = "z44_memorial_hall_colonnade",
                zoneName = "Zona 44 — Sala Conmemorativa (Columnata en Penumbra)",
                minNightIndex = 1,
                worldPosition = new Vector3(-26.5f, hallY, -14.0f),
                preferredVariant = WatcherEncounterVariant.BackTurnedBrokenNeck,
                doorwayHideOffset = new Vector3(-2.8f, 0f, -1.8f),
                relocateNextCornerPosition = new Vector3(-33.5f, hallY, 1.5f)
            });

            // Noche III — Internado: Dormitorio de Internas (Zona 45), Comedor del Patronato (Zona 47) y Celosía (Zona 48)
            vantageNodes.Add(new WatcherVantageNode
            {
                nodeId = "z45_dormitory_far_beds_aisle",
                zoneName = "Zona 45 — Dormitorio de Internas (Pasillo Central entre Camas)",
                minNightIndex = 2,
                worldPosition = new Vector3(-50.0f, hallY, 66.5f),
                preferredVariant = WatcherEncounterVariant.DistantCorridorEnPointe,
                doorwayHideOffset = new Vector3(-3.2f, 0f, 1.5f),
                relocateNextCornerPosition = new Vector3(-50.0f, hallY, 56.5f)
            });

            vantageNodes.Add(new WatcherVantageNode
            {
                nodeId = "z47_patronage_dining_hall_end",
                zoneName = "Zona 47 — Comedor y Salón del Patronato (Cabecera de la Mesa)",
                minNightIndex = 2,
                worldPosition = new Vector3(-50.0f, hallY, 39.5f),
                preferredVariant = WatcherEncounterVariant.UnderWeakSconceSilhouette,
                doorwayHideOffset = new Vector3(-2.8f, 0f, -2.0f),
                relocateNextCornerPosition = new Vector3(-45.5f, hallY, 24.0f)
            });

            // Noche IV — Biblioteca Musical (Zona 21), Jardín de Invierno (Zona 40) y Sótano de Mantenimiento (Zona 41)
            vantageNodes.Add(new WatcherVantageNode
            {
                nodeId = "z21_music_library_stacks",
                zoneName = "Zona 21 — Biblioteca Musical (Fondo entre Estanterías)",
                minNightIndex = 3,
                worldPosition = new Vector3(18.5f, hallY, 72.0f),
                preferredVariant = WatcherEncounterVariant.PeekingFromDoorwayEdge,
                doorwayHideOffset = new Vector3(2.4f, 0f, 1.8f),
                relocateNextCornerPosition = new Vector3(15.0f, hallY, 83.5f)
            });

            vantageNodes.Add(new WatcherVantageNode
            {
                nodeId = "z40_winter_garden_pergola_mist",
                zoneName = "Zona 40 — Jardín de Invierno (Sendero de la Fuente del Cisne)",
                minNightIndex = 3,
                worldPosition = new Vector3(64.0f, 0.0f, 52.0f),
                preferredVariant = WatcherEncounterVariant.DistantCorridorEnPointe,
                doorwayHideOffset = new Vector3(3.5f, 0f, 3.0f),
                relocateNextCornerPosition = new Vector3(68.0f, 0.0f, 64.0f)
            });

            // Noche V — Planta Alta (Galería Mezzanine Zona 49 / Torre del Reloj Zona 52) y Cripta Subterránea (Zona 56)
            vantageNodes.Add(new WatcherVantageNode
            {
                nodeId = "z49_upper_mezzanine_balcony",
                zoneName = "Zona 49 — Galería Superior Mezzanine (Planta Alta)",
                minNightIndex = 4,
                worldPosition = new Vector3(0.0f, roofY, 36.0f),
                preferredVariant = WatcherEncounterVariant.BackTurnedBrokenNeck,
                doorwayHideOffset = new Vector3(-2.6f, 0f, 2.0f),
                relocateNextCornerPosition = new Vector3(0.0f, roofY, 58.0f)
            });

            vantageNodes.Add(new WatcherVantageNode
            {
                nodeId = "z56_subterranean_crypt_nave",
                zoneName = "Zona 56 — Cripta de los Fundadores (Nave Subterránea)",
                minNightIndex = 4,
                worldPosition = new Vector3(0.0f, subY, 18.0f),
                preferredVariant = WatcherEncounterVariant.UnderWeakSconceSilhouette,
                doorwayHideOffset = new Vector3(-2.2f, 0f, 3.5f),
                relocateNextCornerPosition = new Vector3(0.0f, subY, 34.0f)
            });

            // Noche VI — Pasillo Detrás del Escenario / Backstage (Zona 28) y Almacén de Decorados (Zona 29)
            vantageNodes.Add(new WatcherVantageNode
            {
                nodeId = "z28_backstage_long_corridor",
                zoneName = "Zona 28 — Pasillo Detrás del Escenario (Backstage)",
                minNightIndex = 5,
                worldPosition = new Vector3(14.5f, hallY, 95.0f),
                preferredVariant = WatcherEncounterVariant.PeekingFromDoorwayEdge,
                doorwayHideOffset = new Vector3(0f, 0f, 2.2f),
                relocateNextCornerPosition = new Vector3(-4.0f, hallY, 95.0f)
            });

            // Noche VII — Patio de Butacas del Gran Teatro (Zona 31) y Escenario Principal (Zona 32)
            vantageNodes.Add(new WatcherVantageNode
            {
                nodeId = "z31_auditorium_seating_aisle",
                zoneName = "Zona 31 — Patio de Butacas del Gran Teatro (Pasillo Central de Terciopelo)",
                minNightIndex = 6,
                worldPosition = new Vector3(-8.0f, hallY, 132.5f),
                preferredVariant = WatcherEncounterVariant.DistantCorridorEnPointe,
                doorwayHideOffset = new Vector3(-3.5f, 0f, 2.5f),
                relocateNextCornerPosition = new Vector3(-16.0f, hallY, 125.0f)
            });

            vantageNodes.Add(new WatcherVantageNode
            {
                nodeId = "z32_main_stage_wings_shadow",
                zoneName = "Zona 32 — Escenario Principal (Entre Bastidores Laterales)",
                minNightIndex = 6,
                worldPosition = new Vector3(-18.5f, hallY, 106.0f),
                preferredVariant = WatcherEncounterVariant.BackTurnedBrokenNeck,
                doorwayHideOffset = new Vector3(-2.5f, 0f, -2.0f),
                relocateNextCornerPosition = new Vector3(2.5f, hallY, 106.0f)
            });

            // Noche VIII — Exteriores Traseros: Estanque Helado de los Cisnes (Zona 59) y Cochera (Zona 57)
            vantageNodes.Add(new WatcherVantageNode
            {
                nodeId = "z59_frozen_swan_pond_gazebo",
                zoneName = "Zona 59 — Estanque Exterior y Quiosco (Borde de la Niebla)",
                minNightIndex = 7,
                worldPosition = new Vector3(54.0f, 0.0f, 118.0f),
                preferredVariant = WatcherEncounterVariant.DistantCorridorEnPointe,
                doorwayHideOffset = new Vector3(3.5f, 0f, 3.5f),
                relocateNextCornerPosition = new Vector3(46.0f, 0.0f, 108.0f)
            });
        }

        public void RegisterAdditionalVantageNode(WatcherVantageNode node)
        {
            if (node == null || string.IsNullOrEmpty(node.nodeId)) return;
            vantageNodes.Add(node);
        }

        // =========================================================================================
        // 2. CONSTRUCCIÓN DE LA MALLA 3D VOLUMÉTRICA CON DESPLAZAMIENTO (IMAGEN Y)
        // =========================================================================================

        private void BuildVolumetricWatcherGeometry()
        {
            mapsMarionetteFrontal = HorrorConceptTextureProcessor.GetOrBuildFigureMaps(
                HorrorConceptTextureProcessor.HorrorFigurePose.MarionetteY_Frontal,
                1.74f,
                0.22f);

            mapsMarionetteBack = HorrorConceptTextureProcessor.GetOrBuildFigureMaps(
                HorrorConceptTextureProcessor.HorrorFigurePose.MarionetteY_BackBrokenNeck,
                1.74f,
                0.22f);

            watcherRootObj = new GameObject("MarionetteWatcher_3DReliefRoot");
            watcherRootObj.transform.SetParent(transform, false);
            watcherRootObj.transform.position = new Vector3(0f, -100f, 0f);

            Shader spectreShader = Shader.Find("UltimoActo/Horror/VolumetricReliefSpectre");
            if (spectreShader == null)
            {
                spectreShader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            }

            primaryWatcherMat = new Material(spectreShader)
            {
                name = "Mat_MarionetteY_Primary3DRelief"
            };
            secondaryWatcherMat = new Material(spectreShader)
            {
                name = "Mat_MarionetteY_SecondaryShadowShell"
            };

            ApplyMapsToWatcherMaterial(primaryWatcherMat, mapsMarionetteFrontal, 0.068f, 0.036f, 1.45f);
            ApplyMapsToWatcherMaterial(secondaryWatcherMat, mapsMarionetteFrontal, 0.096f, 0.056f, 1.75f);

            // Capa 1: Malla 3D subdividida con desplazamiento real en Z (48x80)
            // En BuildDisplacedReliefMesh la cara con relieve mira hacia -Z local; rotamos 180° en Y dentro del root
            // para que cuando watcherRootObj haga LookAt(jugador), el relieve mire hacia el jugador (+Z del root)
            primaryBodyMeshObj = new GameObject("MarionetteY_Displaced3DMesh_Primary");
            primaryBodyMeshObj.transform.SetParent(watcherRootObj.transform, false);
            primaryBodyMeshObj.transform.localPosition = Vector3.zero;
            primaryBodyMeshObj.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);

            primaryMeshFilter = primaryBodyMeshObj.AddComponent<MeshFilter>();
            MeshRenderer primaryRend = primaryBodyMeshObj.AddComponent<MeshRenderer>();
            primaryRend.sharedMaterial = primaryWatcherMat;
            primaryRend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            if (mapsMarionetteFrontal != null)
            {
                primaryMeshFilter.sharedMesh = mapsMarionetteFrontal.displacedReliefMesh;
            }

            // Capa 2: Envoltura de penumbra/polvo separada en Z para volumen multi-capa y silueta a contraluz
            secondaryDepthLayerObj = new GameObject("MarionetteY_Displaced3DMesh_AuraLayer");
            secondaryDepthLayerObj.transform.SetParent(primaryBodyMeshObj.transform, false);
            secondaryDepthLayerObj.transform.localPosition = new Vector3(0f, 0.01f, 0.06f);
            secondaryDepthLayerObj.transform.localRotation = Quaternion.identity;
            secondaryDepthLayerObj.transform.localScale = new Vector3(1.04f, 1.02f, 1.22f);

            secondaryMeshFilter = secondaryDepthLayerObj.AddComponent<MeshFilter>();
            MeshRenderer secRend = secondaryDepthLayerObj.AddComponent<MeshRenderer>();
            secRend.sharedMaterial = secondaryWatcherMat;
            secRend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            if (mapsMarionetteFrontal != null)
            {
                secondaryMeshFilter.sharedMesh = mapsMarionetteFrontal.displacedReliefMesh;
            }

            // Luz débil de contraluz detrás de la figura para recortar su silueta en pasillos oscuros sin iluminarla nunca de frente
            GameObject rimLightObj = new GameObject("Watcher_WeakBacklightSilhouette");
            rimLightObj.transform.SetParent(watcherRootObj.transform, false);
            rimLightObj.transform.localPosition = new Vector3(0f, 1.25f, -0.55f);
            backSilhouetteRimLight = rimLightObj.AddComponent<Light>();
            backSilhouetteRimLight.type = LightType.Point;
            backSilhouetteRimLight.range = 2.8f;
            backSilhouetteRimLight.intensity = 0f;
            backSilhouetteRimLight.shadows = LightShadows.None;

            SetWatcherVisibilityAlpha(0f);
            watcherRootObj.SetActive(false);
        }

        private static void ApplyMapsToWatcherMaterial(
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
        // 3. BUCLE PRINCIPAL: DETECCIÓN FUERA DE FOV, VISIÓN DE REFILÓN Y HUIDA AL MIRARLA
        // =========================================================================================

        private void Update()
        {
            Camera playerCam = Camera.main;
            if (playerCam == null) return;

            // 3. REGLAS DE JUSTICIA: Si el jugador está leyendo un documento, con el diario abierto o interactuando con un puzle cerca,
            // no spawnear y ocultar suavemente si estaba activa.
            if (IsPlayerBusyWithUIOrClosePuzzle(playerCam.transform.position))
            {
                if (currentState != WatcherState.HiddenWaiting && currentState != WatcherState.Cooldown)
                {
                    HideWatcherImmediately(4.0f);
                }
                return;
            }

            EraVisual localEra = EraVisualManager.Instance != null ? EraVisualManager.Instance.CurrentEra : EraVisual.Glory1929;
            bool isRuins = (localEra == EraVisual.Ruins);

            switch (currentState)
            {
                case WatcherState.HiddenWaiting:
                    if (cooldownTimer > 0f)
                    {
                        cooldownTimer -= Time.deltaTime;
                        break;
                    }
                    TrySpawnWatcherBehindOrInPeriphery(playerCam, localEra);
                    break;

                case WatcherState.StalkingInPeriphery:
                    UpdateActiveStalkingBehavior(playerCam, localEra, isRuins);
                    break;

                case WatcherState.RetreatingOrRelocating:
                    UpdateRetreatOrRelocateBehavior(playerCam, isRuins);
                    break;

                case WatcherState.VanishingGlitch:
                    UpdateVanishingGlitchBehavior(playerCam, isRuins);
                    break;

                case WatcherState.Cooldown:
                    cooldownTimer -= Time.deltaTime;
                    if (cooldownTimer <= 0f)
                    {
                        currentState = WatcherState.HiddenWaiting;
                    }
                    break;
            }
        }

        private void TrySpawnWatcherBehindOrInPeriphery(Camera playerCam, EraVisual localEra)
        {
            Vector3 camPos = playerCam.transform.position;
            Vector3 camFwd = Vector3.ProjectOnPlane(playerCam.transform.forward, Vector3.up).normalized;
            if (camFwd.sqrMagnitude < 0.001f) camFwd = playerCam.transform.forward;

            int currentNight = NightManager.Instance != null ? NightManager.Instance.CurrentNightIndex : 0;

            WatcherVantageNode bestNode = null;
            float bestScore = -999f;

            for (int i = 0; i < vantageNodes.Count; i++)
            {
                WatcherVantageNode node = vantageNodes[i];
                if (node == null || currentNight < node.minNightIndex) continue;

                // Misma planta (diferencia de altura < 2.2 m)
                if (Mathf.Abs(node.worldPosition.y - (camPos.y - 1.6f)) > 2.4f) continue;

                float dist = Vector3.Distance(new Vector3(camPos.x, node.worldPosition.y, camPos.z), node.worldPosition);
                if (dist < minSpawnDistance || dist > maxSpawnDistance) continue;

                Vector3 dirToNode = (node.worldPosition + Vector3.up * 1.1f - camPos).normalized;
                float dot = Vector3.Dot(camFwd, Vector3.ProjectOnPlane(dirToNode, Vector3.up).normalized);

                // REGLA 1: Debe generarse FUERA del campo de visión directo (por detrás o a un lado: dot <= 0.25)
                if (dot > 0.25f) continue;

                // REGLA 1: Línea de visión libre (sin muros cerrados entre el punto de observación y la espalda del jugador)
                if (!HasClearLineOfSight(camPos, node.worldPosition + Vector3.up * 1.15f)) continue;

                // Preferir puntos a 7.5–11.5 m detrás o en diagonal trasera del jugador
                float distPreference = 1.0f - Mathf.Abs(dist - 9.2f) / 6.0f;
                float anglePreference = (dot < -0.15f) ? 1.2f : 0.9f;
                float score = distPreference * anglePreference + UnityEngine.Random.Range(-0.15f, 0.15f);

                if (score > bestScore)
                {
                    bestScore = score;
                    bestNode = node;
                }
            }

            if (bestNode != null)
            {
                SpawnWatcherAtNode(bestNode, playerCam, localEra);
            }
            else
            {
                cooldownTimer = 0.65f;
            }
        }

        private void SpawnWatcherAtNode(WatcherVantageNode node, Camera playerCam, EraVisual localEra)
        {
            activeNode = node;
            encounterCounter++;
            relocatedOnceThisEncounter = false;
            journalRecordedThisEncounter = false;
            stateTimer = 0f;
            directLookTimer = 0f;

            // Variar postura y comportamiento de un encuentro a otro
            int variantRoll = (encounterCounter + (int)node.preferredVariant) % 4;
            activeVariant = (WatcherEncounterVariant)variantRoll;

            bool useBackBrokenNeckPose = (activeVariant == WatcherEncounterVariant.BackTurnedBrokenNeck) ||
                                         (localEra == EraVisual.Ruins && encounterCounter % 2 == 0);
            var chosenMaps = (useBackBrokenNeckPose && mapsMarionetteBack != null)
                ? mapsMarionetteBack
                : mapsMarionetteFrontal;

            if (chosenMaps != null)
            {
                if (primaryMeshFilter != null) primaryMeshFilter.sharedMesh = chosenMaps.displacedReliefMesh;
                if (secondaryMeshFilter != null) secondaryMeshFilter.sharedMesh = chosenMaps.displacedReliefMesh;
                ApplyMapsToWatcherMaterial(primaryWatcherMat, chosenMaps, 0.068f, 0.036f, 1.45f);
                ApplyMapsToWatcherMaterial(secondaryWatcherMat, chosenMaps, 0.096f, 0.056f, 1.75f);
            }

            currentAnchorWorldPos = node.worldPosition;
            // Si la variante es asomando tras una puerta/esquina, inclinar su torso 16 grados como si espiara desde el marco
            currentBodyTiltZ = (activeVariant == WatcherEncounterVariant.PeekingFromDoorwayEdge) ? 16f : 0f;

            if (watcherRootObj != null)
            {
                watcherRootObj.transform.position = currentAnchorWorldPos;
                OrientWatcherTowardsPlayer(playerCam.transform.position, currentBodyTiltZ);
                watcherRootObj.SetActive(true);
            }

            currentAlpha = 0.88f;
            SetWatcherVisibilityAlpha(currentAlpha);
            currentState = WatcherState.StalkingInPeriphery;

            // Sonido sutil 3D a espaldas del jugador (paso en puntas + risa corta inquietante desde atrás)
            if (watcherAudioSource != null)
            {
                watcherAudioSource.transform.position = currentAnchorWorldPos + Vector3.up * 1.45f;
                if (pointeStepAndJointClickClip != null)
                    watcherAudioSource.PlayOneShot(pointeStepAndJointClickClip, 0.34f);
                if (creepyShortLaughClip != null)
                    watcherAudioSource.PlayOneShot(creepyShortLaughClip, 0.65f);
            }

            OnWatcherStateChanged?.Invoke(currentAnchorWorldPos, true);
        }

        private void UpdateActiveStalkingBehavior(Camera playerCam, EraVisual localEra, bool isRuins)
        {
            stateTimer += Time.deltaTime;

            Vector3 camPos = playerCam.transform.position;
            Vector3 watcherEyePos = currentAnchorWorldPos + Vector3.up * 1.22f;
            float distToPlayer = Vector3.Distance(new Vector3(camPos.x, currentAnchorWorldPos.y, camPos.z), currentAnchorWorldPos);

            OrientWatcherTowardsPlayer(camPos, currentBodyTiltZ);
            UpdateWatcherEraAndFlashlightShaderParams(playerCam, isRuins);

            Vector3 dirToWatcher = (watcherEyePos - camPos).normalized;
            float lookDot = Vector3.Dot(playerCam.transform.forward, dirToWatcher);

            // 1. Si el jugador la percibe en su visión periférica (de refilón: lookDot entre 0.22 y 0.80),
            // permanece inmóvil observándolo en la penumbra
            bool seenInPeriphery = (lookDot >= peripheralDotMin && lookDot < directLookDotThreshold);
            if (seenInPeriphery && !journalRecordedThisEncounter && stateTimer >= 0.35f)
            {
                journalRecordedThisEncounter = true;
                RecordWatcherSightingInJournal(localEra);
            }

            // 2. REGLA DE PERSECUCIÓN INVERSA: Si el jugador avanza hacia ella (< minSafeRetreatDistance = 5.4 m),
            // retrocede hacia la sombra / marco de puerta o se desvanece antes de que pueda acercarse
            if (distToPlayer <= minSafeRetreatDistance)
            {
                TriggerRetreatOrCornerRelocation(playerCam, localEra, true);
                return;
            }

            // 3. REGLA DE MIRADA DIRECTA (~0,3 s): Si el jugador se gira y la mira de frente (lookDot >= 0.80)
            // o le apunta directamente con el haz de la linterna durante más de ~0,32 s:
            // desaparece con un parpadeo o reaparece más lejos en la esquina del siguiente giro!
            bool flashLitOnHer = IsFlashlightAimedAtWatcher(playerCam, watcherEyePos);
            if (lookDot >= directLookDotThreshold || flashLitOnHer)
            {
                directLookTimer += Time.deltaTime * (flashLitOnHer ? 1.25f : 1.0f);

                // Micro-temblor de cabeza/articulaciones de marioneta durante las 3 décimas de segundo en que la descubres
                if (primaryBodyMeshObj != null)
                {
                    float twitch = Mathf.Sin(Time.time * 68f) * 3.5f;
                    primaryBodyMeshObj.transform.localRotation = Quaternion.Euler(0f, 180f + twitch, currentBodyTiltZ);
                }

                if (!journalRecordedThisEncounter)
                {
                    journalRecordedThisEncounter = true;
                    RecordWatcherSightingInJournal(localEra);
                }

                if (directLookTimer >= maxDirectLookSeconds)
                {
                    TriggerRetreatOrCornerRelocation(playerCam, localEra, false);
                    return;
                }
            }
            else
            {
                directLookTimer = Mathf.Max(0f, directLookTimer - Time.deltaTime * 0.5f);
            }

            // Si tras 16 segundos el jugador nunca se giró hacia ese lado del pasillo, reciclarla silenciosamente a otro punto detrás de él
            if (stateTimer >= 16.0f && lookDot < 0.0f)
            {
                HideWatcherImmediately(1.5f);
            }
        }

        private void TriggerRetreatOrCornerRelocation(Camera playerCam, EraVisual localEra, bool playerApproachedTooClose)
        {
            // En el primer avistamiento de un encuentro, si el nodo tiene una esquina de siguiente giro a > 6.5 m,
            // puede reaparecer fugazmente más lejos en la esquina siguiente tras un parpadeo de 0.18 s
            if (!relocatedOnceThisEncounter &&
                !playerApproachedTooClose &&
                activeNode != null &&
                activeNode.relocateNextCornerPosition.sqrMagnitude > 1f)
            {
                float distToReloc = Vector3.Distance(playerCam.transform.position, activeNode.relocateNextCornerPosition);
                if (distToReloc >= minSpawnDistance && distToReloc <= maxSpawnDistance + 2.5f)
                {
                    relocatedOnceThisEncounter = true;
                    currentState = WatcherState.RetreatingOrRelocating;
                    stateTimer = 0f;
                    if (FlashlightController.Instance != null)
                    {
                        FlashlightController.Instance.TriggerBriefAnomalyFlicker(0.45f);
                    }
                    if (watcherAudioSource != null && vanishBreathRustleClip != null)
                    {
                        watcherAudioSource.PlayOneShot(vanishBreathRustleClip, 0.35f);
                    }
                    return;
                }
            }

            // De lo contrario, se funde/parpadea retrocediendo tras el marco de puerta o hacia la niebla
            currentState = WatcherState.VanishingGlitch;
            stateTimer = 0f;
            if (FlashlightController.Instance != null)
            {
                FlashlightController.Instance.TriggerBriefAnomalyFlicker(0.55f);
            }
            if (watcherAudioSource != null && vanishBreathRustleClip != null)
            {
                watcherAudioSource.PlayOneShot(vanishBreathRustleClip, 0.38f);
            }
        }

        private void UpdateRetreatOrRelocateBehavior(Camera playerCam, bool isRuins)
        {
            stateTimer += Time.deltaTime;
            UpdateWatcherEraAndFlashlightShaderParams(playerCam, isRuins);

            // Parpadeo rápido (0.22 s) en el que desaparece de donde la miraste y ya está más lejos en la siguiente esquina
            if (stateTimer < 0.16f)
            {
                float flickerAlpha = (Mathf.Sin(stateTimer * 120f) > 0f) ? 0.15f : 0.75f;
                SetWatcherVisibilityAlpha(flickerAlpha);
                if (activeNode != null && watcherRootObj != null)
                {
                    watcherRootObj.transform.position = Vector3.Lerp(
                        currentAnchorWorldPos,
                        currentAnchorWorldPos + activeNode.doorwayHideOffset * 0.6f,
                        stateTimer / 0.16f);
                }
            }
            else
            {
                if (activeNode != null)
                {
                    currentAnchorWorldPos = activeNode.relocateNextCornerPosition;
                }
                currentBodyTiltZ = 14f;
                if (watcherRootObj != null)
                {
                    watcherRootObj.transform.position = currentAnchorWorldPos;
                    OrientWatcherTowardsPlayer(playerCam.transform.position, currentBodyTiltZ);
                }
                directLookTimer = 0.08f; // En la segunda esquina aguanta aún menos si vuelves a mirarla de frente
                stateTimer = 0f;
                SetWatcherVisibilityAlpha(0.82f);
                currentState = WatcherState.StalkingInPeriphery;
            }
        }

        private void UpdateVanishingGlitchBehavior(Camera playerCam, bool isRuins)
        {
            stateTimer += Time.deltaTime;
            UpdateWatcherEraAndFlashlightShaderParams(playerCam, isRuins);

            float t = Mathf.Clamp01(stateTimer / 0.36f);
            // Retrocede hacia la penumbra o detrás del marco de la puerta mientras parpadea y se funde
            if (watcherRootObj != null)
            {
                Vector3 retreatDir = (activeNode != null && activeNode.doorwayHideOffset.sqrMagnitude > 0.1f)
                    ? activeNode.doorwayHideOffset
                    : (currentAnchorWorldPos - playerCam.transform.position).normalized * 1.4f;
                watcherRootObj.transform.position = Vector3.Lerp(currentAnchorWorldPos, currentAnchorWorldPos + retreatDir, t);
            }

            float pulse = (Mathf.Sin(stateTimer * 95f) > 0.2f) ? 0.35f : 1.0f;
            currentAlpha = (1f - t) * 0.85f * pulse;
            SetWatcherVisibilityAlpha(currentAlpha);

            if (t >= 1f)
            {
                HideWatcherImmediately(cooldownBetweenSightings);
            }
        }

        private void HideWatcherImmediately(float nextCooldown)
        {
            SetWatcherVisibilityAlpha(0f);
            if (watcherRootObj != null)
            {
                watcherRootObj.SetActive(false);
            }
            currentState = WatcherState.Cooldown;
            cooldownTimer = nextCooldown;
            OnWatcherStateChanged?.Invoke(currentAnchorWorldPos, false);
        }

        // =========================================================================================
        // 4. ASPECTO POR ÉPOCA (1929 VS RUINAS), RESPUESTA A LINTERNA Y REGLAS DE JUSTICIA
        // =========================================================================================

        private void OrientWatcherTowardsPlayer(Vector3 playerCamPos, float tiltZ)
        {
            if (watcherRootObj == null) return;
            Vector3 lookTarget = new Vector3(playerCamPos.x, watcherRootObj.transform.position.y, playerCamPos.z);
            Vector3 dir = (lookTarget - watcherRootObj.transform.position);
            if (dir.sqrMagnitude > 0.001f)
            {
                watcherRootObj.transform.rotation = Quaternion.LookRotation(dir.normalized, Vector3.up);
            }
            if (primaryBodyMeshObj != null)
            {
                primaryBodyMeshObj.transform.localRotation = Quaternion.Euler(0f, 180f, tiltZ);
            }
        }

        private void UpdateWatcherEraAndFlashlightShaderParams(Camera playerCam, bool isRuins)
        {
            // 2. ASPECTO POR ÉPOCA:
            // - Nunca bien iluminada (silueta oscura con relieve y Rim Light contra la niebla).
            // - En Ruinas: más degradada, cenicienta y con grano/distorsión.
            // - En 1929: más elegante, fría y de porcelana pálida.
            Color eraTint = isRuins
                ? new Color(0.52f, 0.56f, 0.62f, 1f)
                : new Color(0.68f, 0.72f, 0.80f, 1f);

            Color eraRim = isRuins
                ? new Color(0.38f, 0.58f, 0.78f, 1f)
                : new Color(0.75f, 0.82f, 0.94f, 1f);

            Color fogColor = isRuins
                ? new Color(0.03f, 0.04f, 0.05f, 1f)
                : new Color(0.04f, 0.04f, 0.07f, 1f);

            Vector4 flPos = playerCam.transform.position;
            Vector4 flDir = playerCam.transform.forward;
            float flOn = 0f;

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

            Vector4 flParams = new Vector4(0.84f, 26f, 1.35f, flOn);

            ApplyUniforms(primaryWatcherMat, eraTint, eraRim, fogColor, flPos, flDir, flParams, isRuins ? 1.15f : 0.85f);
            ApplyUniforms(secondaryWatcherMat, eraTint * 0.7f, eraRim, fogColor, flPos, flDir, flParams, isRuins ? 1.45f : 1.0f);

            if (backSilhouetteRimLight != null)
            {
                backSilhouetteRimLight.color = eraRim;
                backSilhouetteRimLight.intensity = currentAlpha * (isRuins ? 0.85f : 1.05f);
            }
        }

        private static void ApplyUniforms(
            Material mat,
            Color tint,
            Color rim,
            Color fog,
            Vector4 flPos,
            Vector4 flDir,
            Vector4 flParams,
            float sway)
        {
            if (mat == null) return;
            if (mat.HasProperty("_TintColor")) mat.SetColor("_TintColor", tint);
            if (mat.HasProperty("_RimColor")) mat.SetColor("_RimColor", rim);
            if (mat.HasProperty("_InteriorFogColor")) mat.SetColor("_InteriorFogColor", fog);
            if (mat.HasProperty("_FlashlightWorldPos")) mat.SetVector("_FlashlightWorldPos", flPos);
            if (mat.HasProperty("_FlashlightWorldDir")) mat.SetVector("_FlashlightWorldDir", flDir);
            if (mat.HasProperty("_FlashlightParams")) mat.SetVector("_FlashlightParams", flParams);
            if (mat.HasProperty("_BreathingSway")) mat.SetFloat("_BreathingSway", sway);
        }

        private void SetWatcherVisibilityAlpha(float alpha)
        {
            currentAlpha = alpha;
            if (primaryWatcherMat != null && primaryWatcherMat.HasProperty("_ApparitionAlpha"))
            {
                primaryWatcherMat.SetFloat("_ApparitionAlpha", alpha);
            }
            if (secondaryWatcherMat != null && secondaryWatcherMat.HasProperty("_ApparitionAlpha"))
            {
                secondaryWatcherMat.SetFloat("_ApparitionAlpha", alpha * 0.38f);
            }
            if (backSilhouetteRimLight != null)
            {
                backSilhouetteRimLight.intensity = alpha * 0.95f;
            }
        }

        private static bool IsFlashlightAimedAtWatcher(Camera playerCam, Vector3 watcherEyePos)
        {
            if (FlashlightController.Instance == null ||
                !FlashlightController.Instance.HasFlashlight ||
                !FlashlightController.Instance.IsOn ||
                FlashlightController.Instance.Battery <= 0f)
            {
                return false;
            }

            Transform aim = FlashlightController.Instance.AimTransform != null
                ? FlashlightController.Instance.AimTransform
                : playerCam.transform;

            Vector3 toW = watcherEyePos - aim.position;
            float dist = toW.magnitude;
            if (dist > 18f) return false;
            float dot = Vector3.Dot(aim.forward, toW / Mathf.Max(dist, 0.01f));
            return dot >= 0.87f;
        }

        private static bool HasClearLineOfSight(Vector3 fromCam, Vector3 toTarget)
        {
            Vector3 dir = toTarget - fromCam;
            float dist = dir.magnitude;
            if (dist <= 0.5f) return false;

            if (Physics.Raycast(fromCam, dir / dist, out RaycastHit hit, dist - 0.35f, ~0, QueryTriggerInteraction.Ignore))
            {
                // Si el rayo choca contra un muro o puerta cerrada antes de llegar al punto, no hay línea de visión libre
                if (hit.collider != null && !hit.collider.CompareTag("Player"))
                {
                    return false;
                }
            }
            return true;
        }

        private static bool IsPlayerBusyWithUIOrClosePuzzle(Vector3 playerPos)
        {
            // No aparecer si el jugador está leyendo un documento o con el cursor desbloqueado en un menú/diario/mapa
            if (DocumentUI.Instance != null && DocumentUI.Instance.IsOpen)
            {
                return true;
            }
            if (Cursor.lockState != CursorLockMode.Locked)
            {
                return true;
            }
            if (NightManager.Instance != null && NightManager.Instance.IsTransitioning)
            {
                return true;
            }
            return false;
        }

        private void RecordWatcherSightingInJournal(EraVisual localEra)
        {
            if (activeNode == null) return;
            bool is1929 = (localEra == EraVisual.Glory1929);

            string msg = is1929
                ? "Por el rabillo del ojo has distinguido una figura articulada en puntas observándote desde la penumbra… Al girarte ya no estaba."
                : "Una silueta con tutú desgarrado y cuello quebrado te espiaba desde el fondo del pasillo… Se ha desvanecido en cuanto la miraste.";

            if (NightManager.Instance != null)
            {
                NightManager.Instance.ShowToast(is1929 ? $"[Presencia 1929] {msg}" : $"[Presencia Ruinas] {msg}", 4.2f);
            }

            if (SharedEvidenceJournalManager.Instance == null) return;

            string witness = is1929 ? "Daniela / Julián Vesper (1929)" : "Mateo / Valeria Bell (Ruinas)";
            string eraKey = is1929 ? "1929" : "ruins";
            string entryId = $"watcher_obs_{activeNode.nodeId}_{eraKey}";

            string body =
                $"<b>AVISTAMIENTO PERIFÉRICO — {activeNode.zoneName.ToUpperInvariant()}</b>\n\n" +
                $"• <b>Testigo:</b> {witness} percibió de refilón la figura articulada de la Marioneta Rota observando desde la penumbra a media distancia.\n\n" +
                $"• <b>Comportamiento:</b> Al girar la cámara para mirarla de frente durante más de un instante, la presencia se ocultó tras la esquina sin dejar rastro.\n\n" +
                $"• <b>Nota Cooperativa:</b> Avísale por voz a tu compañero; lo que te observa a ti en tu época puede no ser visible para él aunque mire al mismo rincón.";

            SharedEvidenceJournalManager.Instance.RecordClueOrDocument(
                entryId: entryId,
                title: $"Una presencia observando en {activeNode.zoneName} ({(is1929 ? "1929" : "Ruinas")})",
                subtitle: $"Testigo: {witness} · Visión periférica",
                bodyContent: body,
                category: JournalTabCategory.PuzzleClues,
                visibilityRule: is1929 ? EraVisibilityMode.Only1929 : EraVisibilityMode.OnlyRuins);
        }

        // =========================================================================================
        // 5. AUDIO PROCEDURAL 3D DE LA MARIONETA (PUNTA DE BALLET, ARTICULACIÓN Y SUSURRO DE TUL)
        // =========================================================================================

        private void SetupWatcherAudio()
        {
            watcherAudioSource = gameObject.AddComponent<AudioSource>();
            watcherAudioSource.spatialBlend = 1.0f;
            watcherAudioSource.minDistance = 2.0f;
            watcherAudioSource.maxDistance = 18.0f;
            watcherAudioSource.rolloffMode = AudioRolloffMode.Logarithmic;
            watcherAudioSource.playOnAwake = false;

            pointeStepAndJointClickClip = BuildPointeTapAndJointCreakClip();
            vanishBreathRustleClip = BuildVanishClothRustleClip();
            creepyShortLaughClip = BuildCreepyShortLaughClip();
        }

        private static AudioClip BuildPointeTapAndJointCreakClip()
        {
            int sampleRate = 22050;
            float duration = 0.85f;
            int totalSamples = Mathf.RoundToInt(sampleRate * duration);
            float[] data = new float[totalSamples];

            for (int i = 0; i < totalSamples; i++)
            {
                float t = (float)i / sampleRate;
                // Dos toques secos de zapatilla de punta sobre parquet (t=0.02 y t=0.24) + chasquido de articulación de porcelana/madera
                float tap1 = (t >= 0.02f && t < 0.14f)
                    ? Mathf.Exp(-(t - 0.02f) * 45f) * Mathf.Sin(2f * Mathf.PI * 210f * (t - 0.02f)) * 0.55f
                    : 0f;
                float tap2 = (t >= 0.24f && t < 0.36f)
                    ? Mathf.Exp(-(t - 0.24f) * 52f) * Mathf.Sin(2f * Mathf.PI * 265f * (t - 0.24f)) * 0.42f
                    : 0f;

                float jointCreak = (t >= 0.28f && t < 0.65f)
                    ? Mathf.Sin(2f * Mathf.PI * Mathf.Lerp(520f, 340f, (t - 0.28f) / 0.37f) * t) *
                      Mathf.Exp(-(t - 0.28f) * 10f) * 0.18f
                    : 0f;

                data[i] = Mathf.Clamp(tap1 + tap2 + jointCreak, -0.8f, 0.8f);
            }

            AudioClip clip = AudioClip.Create("Sfx_Watcher_PointeTapAndJoint", totalSamples, 1, sampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }

        private static AudioClip BuildVanishClothRustleClip()
        {
            int sampleRate = 22050;
            float duration = 0.52f;
            int totalSamples = Mathf.RoundToInt(sampleRate * duration);
            float[] data = new float[totalSamples];

            for (int i = 0; i < totalSamples; i++)
            {
                float t = (float)i / sampleRate;
                float norm = (float)i / totalSamples;
                float env = Mathf.Sin(norm * Mathf.PI) * Mathf.Exp(-2.2f * norm);
                float rustle = (Mathf.PerlinNoise(t * 620f, 1.9f) * 2f - 1f) * 0.35f;
                float lowSigh = Mathf.Sin(2f * Mathf.PI * Mathf.Lerp(210f, 130f, norm) * t) * 0.22f;
                data[i] = (rustle + lowSigh) * env * 0.55f;
            }

            AudioClip clip = AudioClip.Create("Sfx_Watcher_VanishRustle", totalSamples, 1, sampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }

        private static AudioClip BuildCreepyShortLaughClip()
        {
            int sampleRate = 22050;
            float duration = 1.05f;
            int totalSamples = Mathf.RoundToInt(sampleRate * duration);
            float[] data = new float[totalSamples];

            // 4 sílabas cortas descendentes de risita susurrada ("ji-ji-ji-j...")
            float[] pulseStarts = { 0.06f, 0.24f, 0.43f, 0.63f };
            float[] pulseLens   = { 0.13f, 0.13f, 0.14f, 0.20f };
            float[] baseFreqs   = { 345f,  305f,  265f,  218f  };
            float[] pulseAmps   = { 0.65f, 0.80f, 0.72f, 0.50f };

            float phase = 0f;
            for (int i = 0; i < totalSamples; i++)
            {
                float t = (float)i / sampleRate;
                float sample = 0f;

                for (int p = 0; p < pulseStarts.Length; p++)
                {
                    float localT = t - pulseStarts[p];
                    if (localT < 0f || localT > pulseLens[p]) continue;

                    float u = localT / pulseLens[p];
                    // Ataque brusco y caída respirada
                    float env = Mathf.Sin(u * Mathf.PI) * Mathf.Exp(-1.6f * u);
                    float pitchDrop = Mathf.Lerp(1.06f, 0.88f, u);
                    float tremolo = 1f + 0.035f * Mathf.Sin(2f * Mathf.PI * 19f * localT);
                    float f0 = baseFreqs[p] * pitchDrop * tremolo;

                    phase += (2f * Mathf.PI * f0) / sampleRate;

                    // Voz espectral con armónicos impares + formante nasal inquietante
                    float voice = Mathf.Sin(phase) * 0.42f
                                + Mathf.Sin(phase * 2.01f) * 0.24f
                                + Mathf.Sin(phase * 3.03f) * 0.14f;

                    // Aire susurrado / rasposo (ruido filtrado modulado por la sílaba)
                    float breathNoise = (Mathf.PerlinNoise(t * 1450f, p * 3.7f) * 2f - 1f) * 0.52f
                                      + (Mathf.PerlinNoise(t * 2650f, p * 7.1f) * 2f - 1f) * 0.28f;

                    sample += (voice * 0.55f + breathNoise * 0.65f) * env * pulseAmps[p];
                }

                // Eco frío corto al final
                if (i > 2400)
                    sample += data[i - 2400] * 0.28f;

                data[i] = Mathf.Clamp(sample * 0.85f, -0.92f, 0.92f);
            }

            AudioClip clip = AudioClip.Create("Sfx_Watcher_CreepyShortLaugh", totalSamples, 1, sampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }
    }
}
