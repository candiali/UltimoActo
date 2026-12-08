using System;
using UnityEngine;
using UltimoActo.Core;

namespace UltimoActo.Narrative
{
    public enum MirrorApparitionTriggerMode
    {
        LookAngleAndDistance = 0,
        FlashlightOrDarkness = 1,
        PuzzleOrNightMilestone = 2
    }

    public enum MirrorReflectionDelayBehavior
    {
        None = 0,
        DelayPlayerReflectionBeforeSpectre = 1,
        AlwaysSubtleLag = 2
    }

    public enum ReflectiveSurfaceCategory
    {
        OvalVanityMirror = 0,       // Espejo ovalado de tocador (ej. Tocadores Zona 12, Camerinos Zonas 26/27)
        RectangularWallMirror = 1,  // Espejo rectangular de pared (ej. Lavabos Zona 15, Aula de Espejos Zona 17)
        FramedPortraitGlass = 2,    // Cristal protector de cuadro o retrato al óleo (ej. Pasillo Principal Zona 5, Galería Zona 10)
        DarkWindowPane = 3          // Cristal de ventana oscura o vitrina (ej. Habitación de Elena Zona 14, Lavabos Zona 15)
    }

    /// <summary>
    /// PARTE 1 (Paso B+) — Datos configurables (ScriptableObject) para espejos, cristales de ventanas y cuadros con presencia 3D (Imagen X):
    /// - Define superficie reflectante (espejo ovalado, espejo rectangular, cuadro con cristal o ventana nocturna),
    ///   zona, noche mínima/máxima, época (Both, Only1929, OnlyRuins, BothDifferent),
    ///   disparadores, retraso del reflejo, abalanzamiento súbito tipo jumpscare contra el cristal,
    ///   rastro de vaho persistente y entrada en el Diario Compartido.
    /// </summary>
    [CreateAssetMenu(fileName = "MirrorHauntingConfig_New", menuName = "Último Acto/Terror Psicológico/Mirror Haunting Config")]
    public class MirrorHauntingConfig : ScriptableObject
    {
        [Header("Identificación y Tipo de Superficie Reflectante")]
        public string mirrorId = "mirror_z12_vanity3_elena";
        public string targetSceneObjectName = "Tocador_3_Este_Elena_Anomalia";
        public ReflectiveSurfaceCategory surfaceCategory = ReflectiveSurfaceCategory.OvalVanityMirror;
        public string zoneName = "Zona 12 — Sala de Tocadores (Tocador n.º 3 de Elena)";
        [Tooltip("Vector normal en coordenadas de mundo hacia donde mira el cristal/cuadro (si es Vector3.zero, se usa el forward local)")]
        public Vector3 worldOutwardNormal = Vector3.zero;
        [Tooltip("Tamaño del cristal reflectante (Ancho, Alto) en metros")]
        public Vector2 surfaceSizeMeters = new Vector2(1.04f, 1.36f);
        [Tooltip("Desplazamiento local del cristal respecto al objeto padre")]
        public Vector3 localSurfaceOffset = new Vector3(0f, 1.62f, -0.255f);

        [Header("Noches y Visibilidad por Época")]
        [Tooltip("Noche mínima en la que se activa (0 = Noche I .. 7 = Noche VIII)")]
        public int minNightIndex = 0;
        public int maxNightIndex = 7;
        public AnomalyAsymmetricVisibility eraVisibility = AnomalyAsymmetricVisibility.BothDifferent;

        [Header("Disparadores y Distancias")]
        public MirrorApparitionTriggerMode triggerMode = MirrorApparitionTriggerMode.LookAngleAndDistance;
        [Tooltip("Distancia máxima a la que se activa la cámara de reflejo real planar (optimización 60 FPS)")]
        public float reflectionActivationDistance = 8.2f;
        public float minTriggerDistance = 1.35f;
        public float maxTriggerDistance = 5.8f;
        public float minLookDot = 0.56f;
        public float directStareDot = 0.90f;
        public float maxDirectStareSeconds = 2.4f;
        public float cooldownSeconds = 20f;

        [Header("Comportamiento del Reflejo, Profundidad 3D y Jumpscare de Cristal")]
        public MirrorReflectionDelayBehavior reflectionDelayBehavior = MirrorReflectionDelayBehavior.DelayPlayerReflectionBeforeSpectre;
        public float reflectionLagSeconds = 0.48f;
        public float initialDepthInsideMirror = 0.46f;
        public float closerVisitDepthInsideMirror = 0.20f;
        public float figureHeightMeters = 1.48f;
        public float meshReliefDisplacementMeters = 0.20f;
        [Tooltip("Si está activo, cuando el jugador se acerca o mantiene la mirada, la figura X se abalanza súbitamente desde el fondo contra el cristal con golpe seco y parpadeo de luz")]
        public bool enableSuddenGlassLungeJumpscare = true;
        [Tooltip("Distancia a la que se dispara el abalanzamiento contra el cristal si el jugador se acerca mirándolo")]
        public float lungeTriggerDistance = 2.65f;

        [Header("Rastro Persistente y Diario Compartido")]
        public bool leaveBreathFogAndHandTrace = true;
        public float postAnomalyFogDuration = 18.0f;
        public string linkedDocumentId = "doc_s3_mirror_back_note";
        public string journalTitle = "Un reflejo en el espejo del tocador de Elena";

        [TextArea(2, 4)]
        public string toast1929 =
            "Tu reflejo se ha retrasado medio compás… y desde el fondo del cristal la figura velada se ha abalanzado hacia ti.";

        [TextArea(2, 4)]
        public string toastRuins =
            "El cristal agrietado ha temblado con un golpe seco desde dentro: el Espectro del Velo ha dejado su marca de vaho.";

        [TextArea(3, 5)]
        public string journalEntry1929 =
            "vio en 1929 cómo su reflejo se desfasaba antes de que al fondo del cristal emergiera en relieve el Espectro del Velo y golpeara el vidrio desde dentro.";

        [TextArea(3, 5)]
        public string journalEntryRuins =
            "vio en las Ruinas al Espectro del Velo abalanzarse desde el fondo oscuro del cristal, dejando un rastro de vaho húmedo y dedos marcados sobre el vidrio.";

        public static MirrorHauntingConfig CreateRuntime(
            string id,
            string targetObjName,
            ReflectiveSurfaceCategory category,
            string zone,
            Vector3 worldNormal,
            Vector2 sizeMeters,
            Vector3 localOffset,
            int minNight,
            AnomalyAsymmetricVisibility vis,
            float initDepth,
            float closerDepth,
            bool enableLunge,
            string docId,
            string title,
            string t1929,
            string tRuins,
            string j1929,
            string jRuins)
        {
            MirrorHauntingConfig cfg = CreateInstance<MirrorHauntingConfig>();
            cfg.name = id;
            cfg.mirrorId = id;
            cfg.targetSceneObjectName = targetObjName;
            cfg.surfaceCategory = category;
            cfg.zoneName = zone;
            cfg.worldOutwardNormal = worldNormal;
            cfg.surfaceSizeMeters = sizeMeters;
            cfg.localSurfaceOffset = localOffset;
            cfg.minNightIndex = minNight;
            cfg.eraVisibility = vis;
            cfg.initialDepthInsideMirror = initDepth;
            cfg.closerVisitDepthInsideMirror = closerDepth;
            cfg.enableSuddenGlassLungeJumpscare = enableLunge;
            cfg.linkedDocumentId = docId;
            cfg.journalTitle = title;
            cfg.toast1929 = t1929;
            cfg.toastRuins = tRuins;
            cfg.journalEntry1929 = j1929;
            cfg.journalEntryRuins = jRuins;
            return cfg;
        }
    }
}
