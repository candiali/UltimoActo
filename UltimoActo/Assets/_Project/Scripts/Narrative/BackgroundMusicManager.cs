using UnityEngine;
using UnityEngine.SceneManagement;
using UltimoActo.Network;

namespace UltimoActo.Narrative
{
    /// <summary>
    /// Reproduce la música de fondo ("Ballet.mp3") de forma suave y atmosférica,
    /// con atenuación automática (voice ducking + filtro paso bajo) cuando cualquiera
    /// de los jugadores habla por el chat de voz LAN para no interferir nunca con la comunicación.
    /// </summary>
    public class BackgroundMusicManager : MonoBehaviour
    {
        public static BackgroundMusicManager Instance { get; private set; }

        [Header("Volúmenes Base")]
        [SerializeField] private float menuBaseVolume = 0.16f;
        [SerializeField] private float gameplayBaseVolume = 0.12f;

        [Header("Atenuación por Chat de Voz (Ducking)")]
        [SerializeField] private float voiceDuckMultiplier = 0.20f;
        [SerializeField] private float voiceHoldSeconds = 0.85f;
        [SerializeField] private float horrorCueDuckMultiplier = 0.35f;

        private AudioSource musicSource;
        private AudioLowPassFilter lowPassFilter;
        private AudioClip balletClip;
        private float voiceHoldTimer;
        private float currentVolume;
        private float currentCutoff = 6500f;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void AutoBootstrap()
        {
            if (Instance != null) return;

            GameObject go = new GameObject("BackgroundMusicManager");
            DontDestroyOnLoad(go);
            go.AddComponent<BackgroundMusicManager>();
        }

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            Instance = this;
            DontDestroyOnLoad(gameObject);

            SetupAudio();
        }

        private void SetupAudio()
        {
            musicSource = gameObject.AddComponent<AudioSource>();
            musicSource.spatialBlend = 0f;
            musicSource.loop = true;
            musicSource.playOnAwake = false;
            musicSource.priority = 200; // Prioridad baja frente a voz y efectos 3D

            lowPassFilter = gameObject.AddComponent<AudioLowPassFilter>();
            lowPassFilter.cutoffFrequency = 6500f;
            lowPassFilter.lowpassResonanceQ = 0.8f;

            balletClip = Resources.Load<AudioClip>("Music/Ballet");
#if UNITY_EDITOR
            if (balletClip == null)
            {
                balletClip = UnityEditor.AssetDatabase.LoadAssetAtPath<AudioClip>(
                    "Assets/_Project/Prefabs/Personajes/Music/Ballet.mp3");
            }
#endif

            if (balletClip != null)
            {
                musicSource.clip = balletClip;
                currentVolume = 0f;
                musicSource.volume = 0f;
                musicSource.Play();
            }
            else
            {
                Debug.LogWarning("[BackgroundMusicManager] No se encontró el clip Music/Ballet.");
            }
        }

        private void Update()
        {
            if (musicSource == null || balletClip == null) return;

            if (!musicSource.isPlaying && !AudioListener.pause)
                musicSource.Play();

            bool isMenu = SceneManager.GetActiveScene().name == "MainMenu";
            float targetVol = isMenu ? menuBaseVolume : gameplayBaseVolume;
            float targetCutoff = isMenu ? 9000f : 5800f;

            // 1. Detectar si algún jugador está hablando en el chat de voz LAN
            bool someoneSpeaking = false;
            if (LanVoiceChatManager.Instance != null)
            {
                someoneSpeaking = LanVoiceChatManager.Instance.IsLocalSpeaking ||
                                  LanVoiceChatManager.Instance.IsRemoteSpeaking;
            }

            if (someoneSpeaking)
                voiceHoldTimer = voiceHoldSeconds;
            else if (voiceHoldTimer > 0f)
                voiceHoldTimer -= Time.unscaledDeltaTime;

            bool voiceDuckActive = voiceHoldTimer > 0f;
            if (voiceDuckActive)
            {
                targetVol *= voiceDuckMultiplier;
                targetCutoff = 1600f; // Despeja las frecuencias medias de la voz humana
            }
            else if (PeripheralWatcherController.Instance != null && PeripheralWatcherController.Instance.IsCurrentlyStalking)
            {
                // Deja espacio a los pasos, susurros y risita 3D de la entidad
                targetVol *= horrorCueDuckMultiplier;
                targetCutoff = 3000f;
            }

            float fadeSpeed = voiceDuckActive ? 10f : 2.0f;
            currentVolume = Mathf.MoveTowards(currentVolume, targetVol, Time.unscaledDeltaTime * fadeSpeed * 0.25f);
            currentCutoff = Mathf.Lerp(currentCutoff, targetCutoff, Time.unscaledDeltaTime * (voiceDuckActive ? 8f : 2.5f));

            musicSource.volume = currentVolume;
            if (lowPassFilter != null)
                lowPassFilter.cutoffFrequency = currentCutoff;
        }
    }
}
