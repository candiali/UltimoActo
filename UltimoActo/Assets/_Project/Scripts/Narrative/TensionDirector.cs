using System;
using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif
using UltimoActo.Core;
using UltimoActo.Network;
using UltimoActo.Player;
using UltimoActo.UI;

namespace UltimoActo.Narrative
{
    /// <summary>
    /// PARTE 3 (Paso D) — SONIDO DE TENSIÓN CONSTANTE Y CONTROLADOR CENTRAL (TensionDirector):
    /// Coordina la atmósfera acústica 3D, las apariciones en espejos/cuadros/ventanas (Parte 1) y la
    /// presencia periférica (Parte 2) manteniendo siempre tensión psicológica, períodos de calma y
    /// claridad total para el chat de voz cooperativo.
    ///
    /// Capas de sonido implementadas:
    /// 1) Pasos detrás del jugador:
    ///    - Pasos 3D (madera, piedra, alfombra) a 3–8 m detrás del jugador cuando avanza solo o tras un rato en silencio.
    ///    - Se detienen en seco en el instante en que el jugador se detiene o gira la cámara hacia atrás.
    ///    - Variante de pasos de zapatillas de punta de ballet (madera y satén) en pasillos y cerca de las aulas/teatro.
    /// 2) Presencia cercana y oclusión por paredes/puertas:
    ///    - Respiración muy baja, roce de tela/velo o susurro ininteligible con nombre ("Elena…", "Mara…") en 3D espacial.
    ///    - Cálculo de oclusión real por Raycast contra paredes/puertas cerradas con AudioLowPassFilter dinámico.
    /// 3) Ambiente de la academia por zona y época:
    ///    - Crujidos de madera a 8–20 m, golpes lejanos de tramoya, notas sueltas de piano desafinado,
    ///      cajita musical muy baja o murmullo de público tras puertas cerradas.
    ///    - En 1929: más limpio y reverberante (ecos de ensayo, cuerdas lejanas);
    ///      en Ruinas: más seco, con viento, goteos, polvo y crujidos estructurales.
    /// 4) Silencio previo y ritmo:
    ///    - 1–2 s antes de una aparición de espejo (X) o presencia periférica (Y), el ambiente cae casi a cero.
    ///    - Cuando X o Y está visible, sube un dron grave casi inaudible + latido muy suave filtrado en paso bajo según distancia.
    /// 5) Control y mezcla (TensionDirector):
    ///    - Ducking automático cuando cualquiera de los dos jugadores habla por el chat de voz (LanVoiceChatManager).
    ///    - Subtítulos opcionales de accesibilidad ("[Pasos detrás]", "[Susurro lejano]") y ajuste de intensidad de terror
    ///      (Suave / Estándar / Intenso), configurables en tiempo real o con [F9].
    /// </summary>
    public class TensionDirector : MonoBehaviour
    {
        public static TensionDirector Instance { get; private set; }

        public const string PrefsSubtitlesKey = "UltimoActo_Horror_Subtitles";
        public const string PrefsIntensityKey = "UltimoActo_Horror_Intensity";

        public enum HorrorIntensityPreset
        {
            Gentle = 0,     // Suave (0.65x frecuencia/volumen)
            Standard = 1,   // Estándar (1.0x)
            Intense = 2     // Intenso (1.35x)
        }

        [Header("Ajustes de Accesibilidad e Intensidad")]
        [SerializeField] private bool showAccessibilitySubtitles = true;
        [SerializeField] private HorrorIntensityPreset intensityPreset = HorrorIntensityPreset.Standard;

        // Fuentes de audio 3D independientes para no saturar y aplicar oclusión individual
        private AudioSource footstepsBehindSource;
        private AudioLowPassFilter footstepsLowPass;

        private AudioSource closePresenceSource;
        private AudioLowPassFilter closePresenceLowPass;

        private AudioSource distantAcademySource;
        private AudioLowPassFilter distantAcademyLowPass;

        private AudioSource droneAndHeartbeatSource;
        private AudioLowPassFilter droneLowPass;

        // Clips procedurales 3D pre-sintetizados en memoria
        private AudioClip clipFootstepParquet;
        private AudioClip clipFootstepStone;
        private AudioClip clipFootstepCarpet;
        private AudioClip clipBalletPointeTaps;
        private AudioClip clipCloseBreathingAndVeil;
        private AudioClip clipInintelligibleWhisper1929;
        private AudioClip clipInintelligibleWhisperRuins;
        private AudioClip clipDistantWoodCreak;
        private AudioClip clipDistantDetunedPianoNote;
        private AudioClip clipDistantFaintMusicBox;
        private AudioClip clipDistantMuffledApplause1929;
        private AudioClip clipDistantRuinsWindAndDrip;
        private AudioClip clipContinuousLowDroneLoop;

        // Seguimiento de movimiento y giro del jugador para los pasos que se paran al detenerte o girarte
        private Vector3 lastPlayerPos;
        private float lastCameraYaw;
        private float playerWalkingContinuousTime;
        private float playerSilentStillTime;
        private bool isFootstepSequenceActive;
        private Vector3 footstepPhantomWorldPos;
        private int remainingPhantomSteps;
        private float nextPhantomStepTime;
        private float footstepSequenceCooldown = 8.0f;

        // Temporizadores de eventos ambientales con períodos de calma garantizados
        private float nextClosePresenceTime = 14.0f;
        private float nextDistantAcademyTime = 9.0f;
        private float silencePrefaceRemaining;
        private float activeApparitionDroneTarget;
        private float currentDroneVolume;
        private float voiceDuckingMultiplier = 1.0f;

        // UI discreta para subtítulos opcionales de accesibilidad y selector rápido [F9]
        private Canvas subtitleCanvas;
        private CanvasGroup subtitleGroup;
        private TextMeshProUGUI subtitleTMP;
        private Coroutine subtitleRoutine;

        public bool SubtitlesEnabled => showAccessibilitySubtitles;
        public HorrorIntensityPreset CurrentIntensity => intensityPreset;

        // =========================================================================================
        // ARRANQUE AUTOMÁTICO (PASO D)
        // =========================================================================================

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void AutoBootstrapTensionDirector()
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

            GameObject go = new GameObject("TensionDirector_HorrorAudio3D");
            Instance = go.AddComponent<TensionDirector>();
        }

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            Instance = this;

            showAccessibilitySubtitles = PlayerPrefs.GetInt(PrefsSubtitlesKey, 1) == 1;
            intensityPreset = (HorrorIntensityPreset)Mathf.Clamp(PlayerPrefs.GetInt(PrefsIntensityKey, 1), 0, 2);
        }

        private void Start()
        {
            SynthesizeAllProcedural3DHorrorClips();
            CreateSpatialAudioSources();
            BuildAccessibilitySubtitleHUD();

            VolumetricHauntedMirror.OnMirrorApparitionEvent -= HandleMirrorApparitionEvent;
            VolumetricHauntedMirror.OnMirrorApparitionEvent += HandleMirrorApparitionEvent;

            PeripheralWatcherController.OnWatcherStateChanged -= HandleWatcherStateChanged;
            PeripheralWatcherController.OnWatcherStateChanged += HandleWatcherStateChanged;

            Camera cam = Camera.main;
            if (cam != null)
            {
                lastPlayerPos = cam.transform.position;
                lastCameraYaw = cam.transform.eulerAngles.y;
            }

            Debug.Log("[TensionDirector] Paso D activo: Pasos 3D detrás del jugador, respiración/susurros con oclusión por paredes, ambiente por época, silencio previo y ducking de voz.");
        }

        private void OnDestroy()
        {
            VolumetricHauntedMirror.OnMirrorApparitionEvent -= HandleMirrorApparitionEvent;
            PeripheralWatcherController.OnWatcherStateChanged -= HandleWatcherStateChanged;
            if (Instance == this) Instance = null;
        }

        // =========================================================================================
        // 1. COORDINACIÓN CON ESPEJOS (PARTE 1) Y PRESENCIA PERIFÉRICA (PARTE 2)
        // =========================================================================================

        private void HandleMirrorApparitionEvent(VolumetricHauntedMirror mirror, bool isLungeJumpscare)
        {
            if (isLungeJumpscare)
            {
                TriggerAccessibilitySubtitle("[Golpe seco desde el interior del cristal]", 2.6f);
            }
            else
            {
                // 4. Silencio previo de 1.4 s antes de que la figura X emerja del todo en el espejo
                TriggerPreApparitionSilence(1.4f);
                TriggerAccessibilitySubtitle("[Silencio súbito · Crujido de azogue]", 2.8f);
            }
        }

        private void HandleWatcherStateChanged(Vector3 watcherPos, bool isAppearing)
        {
            if (isAppearing)
            {
                // Silencio previo breve + toque de zapatillas de punta a espaldas del jugador
                TriggerPreApparitionSilence(1.1f);
                TriggerAccessibilitySubtitle("[Pasos de puntas de ballet detrás de ti]", 2.8f);
            }
        }

        public void TriggerPreApparitionSilence(float seconds)
        {
            silencePrefaceRemaining = Mathf.Max(silencePrefaceRemaining, seconds);
            if (distantAcademySource != null && distantAcademySource.isPlaying)
            {
                distantAcademySource.Stop();
            }
        }

        // =========================================================================================
        // 2. BUCLE DE ACTUALIZACIÓN: DUCKING DE VOZ, PASOS DETRÁS, OCLUSIÓN Y AMBIENTE POR ZONA
        // =========================================================================================

        private void Update()
        {
            HandleQuickAccessibilityInput();

            Camera playerCam = Camera.main;
            if (playerCam == null) return;

            // No disparar eventos de tensión si el jugador está leyendo un documento o en transición de noche
            if ((DocumentUI.Instance != null && DocumentUI.Instance.IsOpen) ||
                (NightManager.Instance != null && NightManager.Instance.IsTransitioning))
            {
                StopPhantomFootstepsImmediately();
                UpdateDroneAndHeartbeatLayer(playerCam, false, 99f);
                return;
            }

            // 5. DUCKING AUTOMÁTICO DEL CHAT DE VOZ:
            // Si el jugador local o el compañero remoto están hablando por micrófono, atenuar las capas de tensión al 28%
            bool voiceActive = LanVoiceChatManager.Instance != null &&
                               (LanVoiceChatManager.Instance.IsLocalSpeaking || LanVoiceChatManager.Instance.IsRemoteSpeaking);
            float targetVoiceDuck = voiceActive ? 0.28f : 1.0f;
            voiceDuckingMultiplier = Mathf.MoveTowards(voiceDuckingMultiplier, targetVoiceDuck, Time.deltaTime * 3.5f);

            if (silencePrefaceRemaining > 0f)
            {
                silencePrefaceRemaining -= Time.deltaTime;
            }

            EraVisual localEra = EraVisualManager.Instance != null ? EraVisualManager.Instance.CurrentEra : EraVisual.Glory1929;
            bool isRuins = (localEra == EraVisual.Ruins);
            int currentNight = NightManager.Instance != null ? NightManager.Instance.CurrentNightIndex : 0;
            float nightEscalation = 1.0f + currentNight * 0.10f; // Crece suavemente de Noche I a Noche VIII
            float presetScale = GetIntensityMultiplier();

            // Capa 1: Pasos detrás del jugador que se callan al detenerte o girarte
            UpdatePhantomFootstepsBehindPlayer(playerCam, isRuins, nightEscalation * presetScale);

            // Capa 2: Presencia cercana (respiración baja, roce de velo o susurro ininteligible) con oclusión por paredes
            UpdateClosePresenceAudioLayer(playerCam, isRuins, nightEscalation * presetScale);

            // Capa 3: Ambiente distante de la academia por zona y época (crujidos, piano desafinado, cajita musical, aplausos)
            UpdateDistantAcademyAudioLayer(playerCam, isRuins, nightEscalation * presetScale);

            // Capa 4: Dron grave + latido suave cuando X o Y están visibles, filtrado en paso bajo según distancia
            bool apparitionActive = CheckIfAnyApparitionIsVisible(playerCam.transform.position, out float closestApparitionDist);
            UpdateDroneAndHeartbeatLayer(playerCam, apparitionActive, closestApparitionDist);
        }

        private void HandleQuickAccessibilityInput()
        {
            // Tecla [F9]: Alternar subtítulos de accesibilidad e intensidad de terror (Suave / Estándar / Intenso)
            bool f9Pressed = false;
#if ENABLE_INPUT_SYSTEM
            if (Keyboard.current != null && Keyboard.current.f9Key.wasPressedThisFrame)
            {
                f9Pressed = true;
            }
#else
            if (Input.GetKeyDown(KeyCode.F9))
            {
                f9Pressed = true;
            }
#endif
            if (f9Pressed)
            {
                CycleAccessibilityAndIntensityPreset();
            }
        }

        public void CycleAccessibilityAndIntensityPreset()
        {
            if (!showAccessibilitySubtitles)
            {
                showAccessibilitySubtitles = true;
                intensityPreset = HorrorIntensityPreset.Gentle;
            }
            else if (intensityPreset == HorrorIntensityPreset.Gentle)
            {
                intensityPreset = HorrorIntensityPreset.Standard;
            }
            else if (intensityPreset == HorrorIntensityPreset.Standard)
            {
                intensityPreset = HorrorIntensityPreset.Intense;
            }
            else
            {
                showAccessibilitySubtitles = false;
                intensityPreset = HorrorIntensityPreset.Standard;
            }

            PlayerPrefs.SetInt(PrefsSubtitlesKey, showAccessibilitySubtitles ? 1 : 0);
            PlayerPrefs.SetInt(PrefsIntensityKey, (int)intensityPreset);
            PlayerPrefs.Save();

            string presetLabel = intensityPreset == HorrorIntensityPreset.Gentle
                ? "Suave"
                : (intensityPreset == HorrorIntensityPreset.Intense ? "Intenso" : "Estándar");
            string subLabel = showAccessibilitySubtitles ? "ACTIVOS" : "DESACTIVADOS";

            if (NightManager.Instance != null)
            {
                NightManager.Instance.ShowToast($"[Ajustes de Terror · F9] Intensidad: {presetLabel} | Subtítulos de Audio: {subLabel}", 3.6f);
            }
        }

        private float GetIntensityMultiplier()
        {
            switch (intensityPreset)
            {
                case HorrorIntensityPreset.Gentle: return 0.65f;
                case HorrorIntensityPreset.Intense: return 1.35f;
                default: return 1.0f;
            }
        }

        // =========================================================================================
        // CAPA 1: PASOS DETRÁS DEL JUGADOR (SE DETIENEN AL PARAR O GIRAR LA CÁMARA)
        // =========================================================================================

        private void UpdatePhantomFootstepsBehindPlayer(Camera playerCam, bool isRuins, float intensityScale)
        {
            Vector3 camPos = playerCam.transform.position;
            Vector3 flatDelta = new Vector3(camPos.x - lastPlayerPos.x, 0f, camPos.z - lastPlayerPos.z);
            float moveSpeed = flatDelta.magnitude / Mathf.Max(Time.deltaTime, 0.001f);
            lastPlayerPos = camPos;

            float currentYaw = playerCam.transform.eulerAngles.y;
            float yawSpeed = Mathf.Abs(Mathf.DeltaAngle(lastCameraYaw, currentYaw)) / Mathf.Max(Time.deltaTime, 0.001f);
            lastCameraYaw = currentYaw;

            bool isPlayerWalking = moveSpeed > 0.65f;
            bool isPlayerTurningFast = yawSpeed > 115f;

            if (isPlayerWalking)
            {
                playerWalkingContinuousTime += Time.deltaTime;
                playerSilentStillTime = 0f;
            }
            else
            {
                playerWalkingContinuousTime = 0f;
                playerSilentStillTime += Time.deltaTime;
            }

            if (footstepSequenceCooldown > 0f)
            {
                footstepSequenceCooldown -= Time.deltaTime * intensityScale;
            }

            if (isFootstepSequenceActive)
            {
                // REGLA CLAVE PARTE 3.1: Si el jugador se detiene después de ir caminando, o gira la cámara
                // hacia la dirección de los pasos (o gira bruscamente para mirar atrás), los pasos SE CALLAN EN SECO.
                Vector3 toSteps = (footstepPhantomWorldPos - camPos).normalized;
                float lookAtStepsDot = Vector3.Dot(playerCam.transform.forward, toSteps);

                if (!isPlayerWalking || isPlayerTurningFast || lookAtStepsDot > 0.05f)
                {
                    StopPhantomFootstepsImmediately();
                    return;
                }

                // Avanzar la posición fantasma 3–7 m detrás de la espalda del jugador y reproducir cada pisada
                if (Time.time >= nextPhantomStepTime)
                {
                    remainingPhantomSteps--;
                    nextPhantomStepTime = Time.time + UnityEngine.Random.Range(0.38f, 0.52f);

                    Vector3 backDir = -Vector3.ProjectOnPlane(playerCam.transform.forward, Vector3.up).normalized;
                    Vector3 sideJitter = playerCam.transform.right * ((remainingPhantomSteps % 2 == 0) ? 0.28f : -0.28f);
                    float followDist = Mathf.Lerp(6.2f, 3.4f, 1f - (remainingPhantomSteps / 6f));
                    footstepPhantomWorldPos = camPos + backDir * followDist + sideJitter + Vector3.down * 1.45f;

                    footstepsBehindSource.transform.position = footstepPhantomWorldPos;
                    ApplyWallOcclusionToFilter(camPos, footstepPhantomWorldPos + Vector3.up * 0.5f, footstepsLowPass, footstepsBehindSource, 0.46f * voiceDuckingMultiplier * intensityScale);

                    AudioClip stepClip = SelectFootstepClipForPosition(camPos, isRuins);
                    if (stepClip != null)
                    {
                        footstepsBehindSource.pitch = UnityEngine.Random.Range(0.93f, 1.06f);
                        footstepsBehindSource.PlayOneShot(stepClip);
                    }

                    if (remainingPhantomSteps <= 0)
                    {
                        isFootstepSequenceActive = false;
                        footstepSequenceCooldown = UnityEngine.Random.Range(14f, 24f);
                    }
                }
                return;
            }

            // Iniciar secuencia de pasos detrás cuando el jugador lleva caminando solo >= 2.6 s y no estamos en silencio previo
            if (silencePrefaceRemaining <= 0f &&
                footstepSequenceCooldown <= 0f &&
                playerWalkingContinuousTime >= 2.6f)
            {
                StartPhantomFootstepSequence(playerCam, isRuins);
            }
        }

        private void StartPhantomFootstepSequence(Camera playerCam, bool isRuins)
        {
            isFootstepSequenceActive = true;
            remainingPhantomSteps = UnityEngine.Random.Range(3, 6);
            nextPhantomStepTime = Time.time + 0.05f;

            Vector3 backDir = -Vector3.ProjectOnPlane(playerCam.transform.forward, Vector3.up).normalized;
            footstepPhantomWorldPos = playerCam.transform.position + backDir * UnityEngine.Random.Range(4.8f, 7.2f) + Vector3.down * 1.45f;

            bool nearBalletOrTheatre = (playerCam.transform.position.z > 42f);
            string sub = nearBalletOrTheatre
                ? "[Pasos de zapatillas de punta detrás de ti]"
                : (isRuins ? "[Pasos sobre escombros detrás de ti]" : "[Pasos sobre el parquet detrás de ti]");
            TriggerAccessibilitySubtitle(sub, 2.4f);
        }

        private void StopPhantomFootstepsImmediately()
        {
            if (!isFootstepSequenceActive) return;
            isFootstepSequenceActive = false;
            remainingPhantomSteps = 0;
            if (footstepsBehindSource != null && footstepsBehindSource.isPlaying)
            {
                footstepsBehindSource.Stop();
            }
            footstepSequenceCooldown = UnityEngine.Random.Range(11f, 19f);
        }

        private AudioClip SelectFootstepClipForPosition(Vector3 pos, bool isRuins)
        {
            // Cerca de las aulas de ensayo, pasillo norte o teatro: pasos de zapatillas de punta de ballet (madera y satén)
            if (pos.z > 44f && UnityEngine.Random.value < 0.58f)
            {
                return clipBalletPointeTaps;
            }
            // Subterráneo, patio o ruinas húmedas: piedra
            if (pos.y < 0.5f || (isRuins && UnityEngine.Random.value < 0.45f))
            {
                return clipFootstepStone;
            }
            // Centro del pasillo principal (alfombra) vs. parquet
            if (Mathf.Abs(pos.x) < 1.5f && pos.z >= 32f && pos.z <= 76f && !isRuins)
            {
                return clipFootstepCarpet;
            }
            return clipFootstepParquet;
        }

        // =========================================================================================
        // CAPA 2: PRESENCIA CERCANA (RESPIRACIÓN, ROCE DE TELA/VELO, SUSURRO CON OCLUSIÓN)
        // =========================================================================================

        private void UpdateClosePresenceAudioLayer(Camera playerCam, bool isRuins, float intensityScale)
        {
            if (silencePrefaceRemaining > 0f) return;

            nextClosePresenceTime -= Time.deltaTime * intensityScale;
            if (nextClosePresenceTime > 0f) return;

            nextClosePresenceTime = UnityEngine.Random.Range(17f, 29f);

            // Posicionar la fuente en una esquina oscura, detrás de una puerta cercana o a un costado trasero (3.5 a 6.5 m)
            Vector3 camPos = playerCam.transform.position;
            float angleOffset = UnityEngine.Random.Range(110f, 250f) * Mathf.Deg2Rad;
            Vector3 localDir = new Vector3(Mathf.Sin(angleOffset), 0f, Mathf.Cos(angleOffset));
            Vector3 worldDir = playerCam.transform.TransformDirection(localDir).normalized;
            float dist = UnityEngine.Random.Range(3.6f, 6.4f);

            Vector3 soundPos = camPos + worldDir * dist;
            closePresenceSource.transform.position = soundPos;

            bool occluded = ApplyWallOcclusionToFilter(
                camPos,
                soundPos,
                closePresenceLowPass,
                closePresenceSource,
                0.34f * voiceDuckingMultiplier * Mathf.Clamp(intensityScale, 0.65f, 1.25f));

            int roll = UnityEngine.Random.Range(0, 3);
            if (roll == 0)
            {
                closePresenceSource.PlayOneShot(clipCloseBreathingAndVeil);
                TriggerAccessibilitySubtitle(occluded ? "[Respiración amortiguada tras el muro]" : "[Respiración baja y roce de velo cerca]", 2.6f);
            }
            else if (roll == 1)
            {
                closePresenceSource.PlayOneShot(isRuins ? clipInintelligibleWhisperRuins : clipInintelligibleWhisper1929);
                TriggerAccessibilitySubtitle(isRuins ? "[Susurro lejano: «…Mara…»]" : "[Susurro lejano: «…Elena…»]", 2.6f);
            }
            else
            {
                closePresenceSource.PlayOneShot(clipBalletPointeTaps);
                TriggerAccessibilitySubtitle("[Roce de satén y madera en la penumbra]", 2.4f);
            }
        }

        // =========================================================================================
        // CAPA 3: AMBIENTE DE LA ACADEMIA POR ZONA Y ÉPOCA (8–20 M CON OCLUSIÓN)
        // =========================================================================================

        private void UpdateDistantAcademyAudioLayer(Camera playerCam, bool isRuins, float intensityScale)
        {
            if (silencePrefaceRemaining > 0f) return;

            nextDistantAcademyTime -= Time.deltaTime * intensityScale;
            if (nextDistantAcademyTime > 0f) return;

            nextDistantAcademyTime = UnityEngine.Random.Range(11f, 21f);

            Vector3 camPos = playerCam.transform.position;
            float randomAngle = UnityEngine.Random.Range(0f, Mathf.PI * 2f);
            float dist = UnityEngine.Random.Range(8.5f, 18.5f);
            Vector3 soundPos = camPos + new Vector3(Mathf.Cos(randomAngle) * dist, UnityEngine.Random.Range(-0.5f, 1.8f), Mathf.Sin(randomAngle) * dist);

            distantAcademySource.transform.position = soundPos;
            ApplyWallOcclusionToFilter(
                camPos,
                soundPos,
                distantAcademyLowPass,
                distantAcademySource,
                0.32f * voiceDuckingMultiplier * Mathf.Clamp(intensityScale, 0.65f, 1.25f));

            // Seleccionar evento según la zona de la academia y la época (1929 vs. Ruinas)
            int zonePick = UnityEngine.Random.Range(0, 4);
            if (zonePick == 0)
            {
                distantAcademySource.PlayOneShot(clipDistantWoodCreak);
                TriggerAccessibilitySubtitle("[Crujido lejano de madera]", 2.2f);
            }
            else if (zonePick == 1)
            {
                // Cerca de Archivo Musical, Aulas o Pasillo Norte: nota suelta de piano desafinado
                distantAcademySource.PlayOneShot(clipDistantDetunedPianoNote);
                TriggerAccessibilitySubtitle("[Nota suelta de piano en la distancia]", 2.5f);
            }
            else if (zonePick == 2)
            {
                // Cajita musical muy baja desde el internado / tocadores
                distantAcademySource.PlayOneShot(clipDistantFaintMusicBox);
                TriggerAccessibilitySubtitle("[Melodía lejana de cajita musical]", 2.6f);
            }
            else
            {
                if (isRuins)
                {
                    distantAcademySource.PlayOneShot(clipDistantRuinsWindAndDrip);
                    TriggerAccessibilitySubtitle("[Viento húmedo y goteo en las ruinas]", 2.3f);
                }
                else
                {
                    distantAcademySource.PlayOneShot(clipDistantMuffledApplause1929);
                    TriggerAccessibilitySubtitle("[Murmullo de público tras puertas cerradas]", 2.5f);
                }
            }
        }

        // =========================================================================================
        // CAPA 4: DRON GRAVE + LATIDO SUAVE CON FILTRO PASO BAJO SEGÚN DISTANCIA A X / Y
        // =========================================================================================

        private bool CheckIfAnyApparitionIsVisible(Vector3 playerPos, out float minDistance)
        {
            minDistance = 99f;
            bool anyActive = false;

            if (PeripheralWatcherController.Instance != null && PeripheralWatcherController.Instance.IsCurrentlyStalking)
            {
                anyActive = true;
                float d = Vector3.Distance(playerPos, PeripheralWatcherController.Instance.CurrentWatcherWorldPosition);
                if (d < minDistance) minDistance = d;
            }

            for (int i = 0; i < VolumetricHauntedMirror.ActiveMirrors.Count; i++)
            {
                VolumetricHauntedMirror m = VolumetricHauntedMirror.ActiveMirrors[i];
                if (m == null) continue;
                float d = Vector3.Distance(playerPos, m.transform.position);
                if (d < 4.8f)
                {
                    anyActive = true;
                    if (d < minDistance) minDistance = d;
                }
            }

            return anyActive;
        }

        private void UpdateDroneAndHeartbeatLayer(Camera playerCam, bool apparitionActive, float distanceToApparition)
        {
            if (droneAndHeartbeatSource == null) return;

            float presetScale = GetIntensityMultiplier();
            float targetVol = apparitionActive
                ? Mathf.Lerp(0.32f, 0.10f, Mathf.Clamp01(distanceToApparition / 12f)) * voiceDuckingMultiplier * presetScale
                : 0.0f;

            currentDroneVolume = Mathf.MoveTowards(currentDroneVolume, targetVol, Time.deltaTime * 0.45f);
            droneAndHeartbeatSource.volume = currentDroneVolume;

            if (droneLowPass != null)
            {
                // Filtro paso bajo según distancia: cuanto más cerca está la figura X o Y, más sube el corte (de 160 Hz a 620 Hz)
                float targetCutoff = apparitionActive
                    ? Mathf.Lerp(620f, 175f, Mathf.Clamp01(distanceToApparition / 12f))
                    : 150f;
                droneLowPass.cutoffFrequency = Mathf.MoveTowards(droneLowPass.cutoffFrequency, targetCutoff, Time.deltaTime * 320f);
            }
        }

        /// <summary>
        /// Calcula oclusión real mediante Raycast entre el oído del jugador y la fuente 3D:
        /// si hay una pared o puerta cerrada en medio, amortigua las frecuencias agudas (cutoff ~580 Hz)
        /// y reduce ligeramente la ganancia para que suene realmente "detrás del tabique".
        /// </summary>
        private static bool ApplyWallOcclusionToFilter(
            Vector3 listenerPos,
            Vector3 sourcePos,
            AudioLowPassFilter lowPass,
            AudioSource source,
            float unoccludedVolume)
        {
            Vector3 dir = sourcePos - listenerPos;
            float dist = dir.magnitude;
            bool isOccluded = false;

            if (dist > 0.4f && Physics.Raycast(listenerPos, dir / dist, out RaycastHit hit, dist - 0.25f, ~0, QueryTriggerInteraction.Ignore))
            {
                if (hit.collider != null && !hit.collider.CompareTag("Player"))
                {
                    isOccluded = true;
                }
            }

            if (lowPass != null)
            {
                lowPass.cutoffFrequency = isOccluded ? 580f : 4800f;
            }
            if (source != null)
            {
                source.volume = isOccluded ? (unoccludedVolume * 0.68f) : unoccludedVolume;
            }
            return isOccluded;
        }

        // =========================================================================================
        // 3. SUBTÍTULOS OPCIONALES DE ACCESIBILIDAD ("[Pasos detrás]", "[Susurro lejano]")
        // =========================================================================================

        private void BuildAccessibilitySubtitleHUD()
        {
            GameObject canvasObj = new GameObject("HorrorAccessibilitySubtitles_Canvas");
            canvasObj.transform.SetParent(transform, false);
            subtitleCanvas = canvasObj.AddComponent<Canvas>();
            subtitleCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
            subtitleCanvas.sortingOrder = 115;

            CanvasScaler scaler = canvasObj.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;

            GameObject pillObj = new GameObject("SubtitlePill");
            pillObj.transform.SetParent(canvasObj.transform, false);
            RectTransform rt = pillObj.AddComponent<RectTransform>();
            rt.anchorMin = new Vector2(0.5f, 0f);
            rt.anchorMax = new Vector2(0.5f, 0f);
            rt.pivot = new Vector2(0.5f, 0f);
            rt.anchoredPosition = new Vector2(0f, 118f);
            rt.sizeDelta = new Vector2(640f, 36f);

            Image bg = pillObj.AddComponent<Image>();
            bg.color = new Color(0.05f, 0.04f, 0.07f, 0.78f);
            bg.raycastTarget = false;

            subtitleGroup = pillObj.AddComponent<CanvasGroup>();
            subtitleGroup.alpha = 0f;
            subtitleGroup.blocksRaycasts = false;
            subtitleGroup.interactable = false;

            GameObject txtObj = new GameObject("SubtitleTMP");
            txtObj.transform.SetParent(rt, false);
            RectTransform txtRt = txtObj.AddComponent<RectTransform>();
            txtRt.anchorMin = Vector2.zero;
            txtRt.anchorMax = Vector2.one;
            txtRt.offsetMin = new Vector2(12f, 2f);
            txtRt.offsetMax = new Vector2(-12f, -2f);

            subtitleTMP = txtObj.AddComponent<TextMeshProUGUI>();
            subtitleTMP.fontSize = 17.5f;
            subtitleTMP.fontStyle = FontStyles.Italic;
            subtitleTMP.color = new Color(0.88f, 0.84f, 0.76f, 0.96f);
            subtitleTMP.alignment = TextAlignmentOptions.Center;
            subtitleTMP.raycastTarget = false;
        }

        public void TriggerAccessibilitySubtitle(string text, float duration = 2.4f)
        {
            if (!showAccessibilitySubtitles || subtitleTMP == null || subtitleGroup == null) return;

            subtitleTMP.text = text;
            if (subtitleRoutine != null) StopCoroutine(subtitleRoutine);
            subtitleRoutine = StartCoroutine(SubtitleFadeRoutine(duration));
        }

        private IEnumerator SubtitleFadeRoutine(float holdSeconds)
        {
            subtitleGroup.alpha = 1f;
            yield return new WaitForSecondsRealtime(holdSeconds);
            float t = 0f;
            while (t < 0.55f)
            {
                t += Time.unscaledDeltaTime;
                subtitleGroup.alpha = Mathf.Lerp(1f, 0f, t / 0.55f);
                yield return null;
            }
            subtitleGroup.alpha = 0f;
            subtitleRoutine = null;
        }

        // =========================================================================================
        // 4. SÍNTESIS PROCEDURAL DE TODAS LAS CAPAS DE AUDIO 3D
        // =========================================================================================

        private void CreateSpatialAudioSources()
        {
            footstepsBehindSource = Create3DSource("Audio3D_FootstepsBehind", 1.5f, 14.0f, out footstepsLowPass);
            closePresenceSource = Create3DSource("Audio3D_ClosePresence", 1.2f, 11.0f, out closePresenceLowPass);
            distantAcademySource = Create3DSource("Audio3D_DistantAcademy", 3.5f, 24.0f, out distantAcademyLowPass);

            droneAndHeartbeatSource = Create3DSource("Audio2D_LowDroneAndHeartbeat", 1.0f, 16.0f, out droneLowPass);
            droneAndHeartbeatSource.spatialBlend = 0.15f; // Envolvente cercano al jugador
            droneAndHeartbeatSource.loop = true;
            droneAndHeartbeatSource.volume = 0f;
            droneAndHeartbeatSource.clip = clipContinuousLowDroneLoop;
            droneAndHeartbeatSource.Play();
        }

        private AudioSource Create3DSource(string name, float minDist, float maxDist, out AudioLowPassFilter lowPass)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(transform, false);
            AudioSource src = go.AddComponent<AudioSource>();
            src.spatialBlend = 1.0f;
            src.rolloffMode = AudioRolloffMode.Logarithmic;
            src.minDistance = minDist;
            src.maxDistance = maxDist;
            src.playOnAwake = false;
            src.dopplerLevel = 0.15f;

            lowPass = go.AddComponent<AudioLowPassFilter>();
            lowPass.cutoffFrequency = 4800f;
            return src;
        }

        private void SynthesizeAllProcedural3DHorrorClips()
        {
            const int sr = 22050;

            clipFootstepParquet = BuildSingleFootstepClip(sr, 165f, 0.22f, true);
            clipFootstepStone = BuildSingleFootstepClip(sr, 280f, 0.18f, false);
            clipFootstepCarpet = BuildSingleFootstepClip(sr, 95f, 0.20f, false);
            clipBalletPointeTaps = BuildBalletPointeTapsClip(sr);

            clipCloseBreathingAndVeil = BuildCloseBreathingAndVeilClip(sr);
            clipInintelligibleWhisper1929 = BuildWhisperClip(sr, true);
            clipInintelligibleWhisperRuins = BuildWhisperClip(sr, false);

            clipDistantWoodCreak = BuildDistantWoodCreakClip(sr);
            clipDistantDetunedPianoNote = BuildDetunedPianoNoteClip(sr);
            clipDistantFaintMusicBox = BuildFaintMusicBoxPhraseClip(sr);
            clipDistantMuffledApplause1929 = BuildMuffledApplauseClip(sr);
            clipDistantRuinsWindAndDrip = BuildRuinsWindAndDripClip(sr);

            clipContinuousLowDroneLoop = BuildLowDroneAndHeartbeatLoopClip(sr);
        }

        private static AudioClip BuildSingleFootstepClip(int sr, float baseFreq, float dur, bool woodResonance)
        {
            int count = Mathf.RoundToInt(sr * dur);
            float[] data = new float[count];
            for (int i = 0; i < count; i++)
            {
                float t = (float)i / sr;
                float heelEnv = Mathf.Exp(-t * 36f);
                float toeEnv = (t > 0.045f) ? Mathf.Exp(-(t - 0.045f) * 44f) * 0.65f : 0f;
                float thud = Mathf.Sin(2f * Mathf.PI * baseFreq * t) * heelEnv
                           + Mathf.Sin(2f * Mathf.PI * (baseFreq * 1.32f) * t) * toeEnv;
                float creak = woodResonance
                    ? Mathf.Sin(2f * Mathf.PI * 410f * t) * Mathf.Exp(-t * 18f) * 0.18f
                    : 0f;
                float grit = (Mathf.PerlinNoise(t * 720f, baseFreq * 0.1f) * 2f - 1f) * (heelEnv + toeEnv) * 0.22f;
                data[i] = Mathf.Clamp((thud * 0.55f + creak + grit) * 0.75f, -0.9f, 0.9f);
            }
            AudioClip c = AudioClip.Create("Sfx_Step_" + baseFreq, count, 1, sr, false);
            c.SetData(data, 0);
            return c;
        }

        private static AudioClip BuildBalletPointeTapsClip(int sr)
        {
            float dur = 0.72f;
            int count = Mathf.RoundToInt(sr * dur);
            float[] data = new float[count];
            float[] tapTimes = { 0.02f, 0.24f, 0.44f };

            for (int i = 0; i < count; i++)
            {
                float t = (float)i / sr;
                float sample = 0f;
                for (int k = 0; k < tapTimes.Length; k++)
                {
                    float dt = t - tapTimes[k];
                    if (dt >= 0f && dt < 0.15f)
                    {
                        float env = Mathf.Exp(-dt * 48f);
                        // Golpe hueco de puntera de satén y bloque de madera sobre entarimado
                        sample += (Mathf.Sin(2f * Mathf.PI * (245f + k * 22f) * dt) * 0.55f +
                                   Mathf.Sin(2f * Mathf.PI * 690f * dt) * 0.25f) * env;
                    }
                }
                data[i] = Mathf.Clamp(sample * 0.65f, -0.85f, 0.85f);
            }
            AudioClip c = AudioClip.Create("Sfx_BalletPointeTaps", count, 1, sr, false);
            c.SetData(data, 0);
            return c;
        }

        private static AudioClip BuildCloseBreathingAndVeilClip(int sr)
        {
            float dur = 2.2f;
            int count = Mathf.RoundToInt(sr * dur);
            float[] data = new float[count];
            for (int i = 0; i < count; i++)
            {
                float t = (float)i / sr;
                // Inhalación corta (0..0.8s) + exhalación temblorosa (0.9..2.1s)
                float inhale = (t < 0.8f) ? Mathf.Sin((t / 0.8f) * Mathf.PI) * 0.45f : 0f;
                float exhale = (t >= 0.9f && t < 2.1f) ? Mathf.Sin(((t - 0.9f) / 1.2f) * Mathf.PI) * 0.72f : 0f;
                float breathEnv = inhale + exhale;

                float air = (Mathf.PerlinNoise(t * 360f, 2.7f) * 2f - 1f) * 0.42f;
                float throatFormant = Mathf.Sin(2f * Mathf.PI * 290f * t + Mathf.Sin(t * 14f) * 0.5f) * 0.18f;
                data[i] = Mathf.Clamp((air + throatFormant) * breathEnv * 0.68f, -0.8f, 0.8f);
            }
            AudioClip c = AudioClip.Create("Sfx_CloseBreathingVeil", count, 1, sr, false);
            c.SetData(data, 0);
            return c;
        }

        private static AudioClip BuildWhisperClip(int sr, bool is1929)
        {
            float dur = 1.9f;
            int count = Mathf.RoundToInt(sr * dur);
            float[] data = new float[count];
            float fBase = is1929 ? 415f : 310f;

            for (int i = 0; i < count; i++)
            {
                float t = (float)i / sr;
                float norm = (float)i / count;
                // Tres sílabas susurradas ("E-le-na..." o "...Ma-ra...")
                float syl = Mathf.Abs(Mathf.Sin(norm * Mathf.PI * 3f)) * Mathf.Sin(norm * Mathf.PI);
                float aspirate = (Mathf.PerlinNoise(t * 580f, is1929 ? 1.4f : 6.2f) * 2f - 1f) * 0.45f;
                float formant = Mathf.Sin(2f * Mathf.PI * fBase * t + aspirate * 1.8f) * 0.22f;
                data[i] = Mathf.Clamp((aspirate + formant) * syl * 0.62f, -0.8f, 0.8f);
            }
            AudioClip c = AudioClip.Create(is1929 ? "Sfx_Whisper1929" : "Sfx_WhisperRuins", count, 1, sr, false);
            c.SetData(data, 0);
            return c;
        }

        private static AudioClip BuildDistantWoodCreakClip(int sr)
        {
            float dur = 1.6f;
            int count = Mathf.RoundToInt(sr * dur);
            float[] data = new float[count];
            for (int i = 0; i < count; i++)
            {
                float t = (float)i / sr;
                float norm = (float)i / count;
                float env = Mathf.Sin(norm * Mathf.PI) * Mathf.Exp(-1.4f * norm);
                float pitchMod = Mathf.Lerp(145f, 88f, norm) + Mathf.Sin(t * 28f) * 14f;
                float wave = Mathf.Sin(2f * Mathf.PI * pitchMod * t) * 0.55f
                           + Mathf.Sin(2f * Mathf.PI * (pitchMod * 2.04f) * t) * 0.25f;
                data[i] = wave * env * 0.55f;
            }
            AudioClip c = AudioClip.Create("Sfx_DistantWoodCreak", count, 1, sr, false);
            c.SetData(data, 0);
            return c;
        }

        private static AudioClip BuildDetunedPianoNoteClip(int sr)
        {
            float dur = 2.8f;
            int count = Mathf.RoundToInt(sr * dur);
            float[] data = new float[count];
            // Mi4 ligeramente desafinado entre dos cuerdas del mismo martillo (329.6 Hz y 332.1 Hz)
            float f1 = 329.63f;
            float f2 = 332.15f;
            for (int i = 0; i < count; i++)
            {
                float t = (float)i / sr;
                float env = Mathf.Clamp01(t / 0.012f) * Mathf.Exp(-t * 1.45f);
                float w = Mathf.Sin(2f * Mathf.PI * f1 * t) * 0.42f
                        + Mathf.Sin(2f * Mathf.PI * f2 * t) * 0.38f
                        + Mathf.Sin(2f * Mathf.PI * (f1 * 2f) * t) * 0.16f * Mathf.Exp(-t * 2.6f);
                data[i] = w * env * 0.52f;
            }
            AudioClip c = AudioClip.Create("Sfx_DetunedPianoNote", count, 1, sr, false);
            c.SetData(data, 0);
            return c;
        }

        private static AudioClip BuildFaintMusicBoxPhraseClip(int sr)
        {
            float dur = 2.5f;
            int count = Mathf.RoundToInt(sr * dur);
            float[] data = new float[count];
            float[] notes = { 659.25f, 783.99f, 987.77f, 783.99f }; // Mi5 - Sol5 - Si5 - Sol5
            float[] times = { 0.05f, 0.62f, 1.18f, 1.76f };

            for (int i = 0; i < count; i++)
            {
                float t = (float)i / sr;
                float s = 0f;
                for (int n = 0; n < notes.Length; n++)
                {
                    float dt = t - times[n];
                    if (dt >= 0f)
                    {
                        float env = Mathf.Exp(-dt * 3.8f);
                        s += Mathf.Sin(2f * Mathf.PI * notes[n] * dt) * env * 0.32f;
                    }
                }
                data[i] = Mathf.Clamp(s * 0.65f, -0.8f, 0.8f);
            }
            AudioClip c = AudioClip.Create("Sfx_FaintMusicBoxPhrase", count, 1, sr, false);
            c.SetData(data, 0);
            return c;
        }

        private static AudioClip BuildMuffledApplauseClip(int sr)
        {
            float dur = 2.4f;
            int count = Mathf.RoundToInt(sr * dur);
            float[] data = new float[count];
            for (int i = 0; i < count; i++)
            {
                float t = (float)i / sr;
                float norm = (float)i / count;
                float env = Mathf.Sin(norm * Mathf.PI);
                float clapBurst = Mathf.Abs(Mathf.Sin(t * 24f) * Mathf.Cos(t * 37f));
                float murmur = (Mathf.PerlinNoise(t * 220f, 4.4f) * 2f - 1f) * 0.35f * clapBurst;
                float hallBoom = Mathf.Sin(2f * Mathf.PI * 130f * t) * 0.18f;
                data[i] = (murmur + hallBoom) * env * 0.55f;
            }
            AudioClip c = AudioClip.Create("Sfx_MuffledApplause1929", count, 1, sr, false);
            c.SetData(data, 0);
            return c;
        }

        private static AudioClip BuildRuinsWindAndDripClip(int sr)
        {
            float dur = 2.4f;
            int count = Mathf.RoundToInt(sr * dur);
            float[] data = new float[count];
            for (int i = 0; i < count; i++)
            {
                float t = (float)i / sr;
                float norm = (float)i / count;
                float windEnv = Mathf.Sin(norm * Mathf.PI);
                float wind = Mathf.Sin(2f * Mathf.PI * (112f + Mathf.Sin(t * 2.5f) * 18f) * t) * 0.25f * windEnv;

                float drip = 0f;
                if (t >= 0.85f && t < 0.98f)
                {
                    float dt = t - 0.85f;
                    drip = Mathf.Sin(2f * Mathf.PI * Mathf.Lerp(620f, 920f, dt / 0.13f) * dt) * Mathf.Exp(-dt * 38f) * 0.48f;
                }
                data[i] = Mathf.Clamp(wind + drip, -0.8f, 0.8f);
            }
            AudioClip c = AudioClip.Create("Sfx_RuinsWindAndDrip", count, 1, sr, false);
            c.SetData(data, 0);
            return c;
        }

        private static AudioClip BuildLowDroneAndHeartbeatLoopClip(int sr)
        {
            float dur = 4.0f; // 4 segundos en bucle continuo (3 latidos lentos de 75 BPM = 0.8 s por ciclo, o 60 BPM = 1.0 s)
            int count = Mathf.RoundToInt(sr * dur);
            float[] data = new float[count];

            for (int i = 0; i < count; i++)
            {
                float t = (float)i / sr;
                // Dron sub-grave de 55 Hz (La1) + quinta justa de 82.4 Hz (Mi2)
                float drone = Mathf.Sin(2f * Mathf.PI * 55.0f * t) * 0.34f
                            + Mathf.Sin(2f * Mathf.PI * 82.41f * t) * 0.22f
                            + Mathf.Sin(2f * Mathf.PI * 110.0f * t) * 0.12f;

                // Latido cardíaco suave cada 1.0 s (lub-dub en 0.05s y 0.24s de cada segundo)
                float beatPhase = t % 1.0f;
                float lub = (beatPhase >= 0.04f && beatPhase < 0.18f)
                    ? Mathf.Sin(2f * Mathf.PI * 48f * (beatPhase - 0.04f)) * Mathf.Exp(-(beatPhase - 0.04f) * 24f) * 0.55f
                    : 0f;
                float dub = (beatPhase >= 0.24f && beatPhase < 0.38f)
                    ? Mathf.Sin(2f * Mathf.PI * 42f * (beatPhase - 0.24f)) * Mathf.Exp(-(beatPhase - 0.24f) * 28f) * 0.42f
                    : 0f;

                data[i] = Mathf.Clamp((drone + lub + dub) * 0.68f, -0.9f, 0.9f);
            }

            AudioClip c = AudioClip.Create("Sfx_LowDroneAndHeartbeatLoop", count, 1, sr, false);
            c.SetData(data, 0);
            return c;
        }
    }
}
