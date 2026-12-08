using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif
#if ULTIMOACTO_NETCODE
using Unity.Netcode;
#endif

namespace UltimoActo.UI
{
    /// <summary>
    /// Tarjeta breve de presentación del personaje al iniciar la partida ("Eres ella dentro de esta historia").
    /// Jugador 1 / Host -> Concept_Protagonista_A (Clara Vance).
    /// Jugador 2 / Cliente -> Concept_Protagonista_B (Lucía Mercier).
    /// </summary>
    public class ProtagonistIntroUI : MonoBehaviour
    {
        public static ProtagonistIntroUI Instance { get; private set; }

        private CanvasGroup canvasGroup;
        private float elapsed;
        private bool closing;
        private const float DisplayDuration = 5.0f;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void AutoBootstrap()
        {
            if (SceneManager.GetActiveScene().name == "MainMenu") return;
            if (Instance != null) return;

            GameObject go = new GameObject("ProtagonistIntroUI");
            go.AddComponent<ProtagonistIntroUI>();
        }

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            Instance = this;
            BuildIntroCard();
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        private void BuildIntroCard()
        {
            bool isSecondPlayer = false;
#if ULTIMOACTO_NETCODE
            if (NetworkManager.Singleton != null && NetworkManager.Singleton.IsClient && !NetworkManager.Singleton.IsServer)
                isSecondPlayer = true;
#endif

            string portraitPath = isSecondPlayer ? "Portraits/Concept_Protagonista_B" : "Portraits/Concept_Protagonista_A";
            string charName = isSecondPlayer ? "LUCÍA MERCIER" : "CLARA VANCE";
            string roleLine = isSecondPlayer
                ? "FOTÓGRAFA Y REPORTERA DE CAMPO · ÉPOCA RUINAS"
                : "ARCHIVISTA E INVESTIGADORA · ÉPOCA 1929";
            string storyDesc = isSecondPlayer
                ? "Eres <b>Lucía Mercier</b> dentro de esta historia. Recorres la Academia Vesper abandonada con tu cámara y grabadora para seguir los rastros físicos que dejaron atrás."
                : "Eres <b>Clara Vance</b> dentro de esta historia. Investiga los expedientes, partituras y secretos de la Academia Vesper durante la noche de su clausura en 1929.";

            // Recorte limpio de la vista frontal del concept sheet (sin textos externos)
            Rect uvCrop = isSecondPlayer
                ? new Rect(0.15f, 0.42f, 0.20f, 0.50f)
                : new Rect(0.28f, 0.42f, 0.20f, 0.50f);

            Canvas canvas = gameObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 140;

            CanvasScaler scaler = gameObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;

            canvasGroup = gameObject.AddComponent<CanvasGroup>();
            canvasGroup.alpha = 1f;
            canvasGroup.blocksRaycasts = false;

            GameObject card = new GameObject("ProtagonistCard");
            card.transform.SetParent(transform, false);
            RectTransform crt = card.AddComponent<RectTransform>();
            crt.anchorMin = new Vector2(0.5f, 0.5f);
            crt.anchorMax = new Vector2(0.5f, 0.5f);
            crt.pivot = new Vector2(0.5f, 0.5f);
            crt.anchoredPosition = new Vector2(0f, 20f);
            crt.sizeDelta = new Vector2(720f, 330f);

            Image bg = card.AddComponent<Image>();
            bg.color = new Color(0.18f, 0.045f, 0.065f, 0.97f); // Fondo vino oscuro elegante

            Outline cOut = card.AddComponent<Outline>();
            cOut.effectColor = new Color(0.84f, 0.70f, 0.40f, 0.80f);
            cOut.effectDistance = new Vector2(2f, -2f);

            // Marco papel envejecido para retrato
            GameObject photoMat = new GameObject("VintagePhotoMat");
            photoMat.transform.SetParent(card.transform, false);
            RectTransform mrt = photoMat.AddComponent<RectTransform>();
            mrt.anchorMin = new Vector2(0f, 0.5f);
            mrt.anchorMax = new Vector2(0f, 0.5f);
            mrt.pivot = new Vector2(0f, 0.5f);
            mrt.anchoredPosition = new Vector2(22f, 0f);
            mrt.sizeDelta = new Vector2(196f, 272f);
            Image mImg = photoMat.AddComponent<Image>();
            mImg.color = new Color(0.84f, 0.76f, 0.61f, 1f);

            // Retrato
            GameObject imgObj = new GameObject("Portrait");
            imgObj.transform.SetParent(photoMat.transform, false);
            RectTransform irt = imgObj.AddComponent<RectTransform>();
            irt.anchorMin = Vector2.zero;
            irt.anchorMax = Vector2.one;
            irt.offsetMin = new Vector2(6f, 6f);
            irt.offsetMax = new Vector2(-6f, -6f);

            RawImage raw = imgObj.AddComponent<RawImage>();
            Texture2D tex = Resources.Load<Texture2D>(portraitPath);
            if (tex != null)
            {
                raw.texture = tex;
                raw.uvRect = uvCrop;
                raw.color = new Color(0.90f, 0.78f, 0.62f, 1f); // Tinte vintage cálido
            }
            else
            {
                raw.color = new Color(0.15f, 0.13f, 0.12f, 1f);
            }

            // Textos de identidad
            GameObject txtObj = new GameObject("IdentityText");
            txtObj.transform.SetParent(card.transform, false);
            RectTransform trt = txtObj.AddComponent<RectTransform>();
            trt.anchorMin = new Vector2(0f, 0f);
            trt.anchorMax = new Vector2(1f, 1f);
            trt.offsetMin = new Vector2(238f, 24f);
            trt.offsetMax = new Vector2(-24f, -24f);

            TextMeshProUGUI tmp = txtObj.AddComponent<TextMeshProUGUI>();
            tmp.fontSize = 18f;
            tmp.color = new Color(0.95f, 0.91f, 0.82f, 1f);
            tmp.alignment = TextAlignmentOptions.TopLeft;
            tmp.text =
                $"<size=13><color=#B89F72>TU IDENTIDAD EN LA ACADEMIA VESPER</color></size>\n" +
                $"<size=30><b><color=#D8B468>{charName}</color></b></size>\n" +
                $"<size=14><color=#C8A86E>{roleLine}</color></size>\n\n" +
                $"<size=17>{storyDesc}</size>\n\n" +
                $"<size=13><color=#9E9585>Pulsa [E] o [Espacio] para continuar…</color></size>";
        }

        private void Update()
        {
            elapsed += Time.unscaledDeltaTime;

            bool dismiss = elapsed >= DisplayDuration;
#if ENABLE_INPUT_SYSTEM
            var kb = Keyboard.current;
            var ms = Mouse.current;
            if (elapsed > 0.4f && ((kb != null && (kb.eKey.wasPressedThisFrame || kb.spaceKey.wasPressedThisFrame || kb.escapeKey.wasPressedThisFrame)) ||
                                   (ms != null && ms.leftButton.wasPressedThisFrame)))
                dismiss = true;
#else
            if (elapsed > 0.4f && (Input.GetKeyDown(KeyCode.E) || Input.GetKeyDown(KeyCode.Space) || Input.GetKeyDown(KeyCode.Escape) || Input.GetMouseButtonDown(0)))
                dismiss = true;
#endif
            if (dismiss) closing = true;

            if (closing && canvasGroup != null)
            {
                canvasGroup.alpha = Mathf.MoveTowards(canvasGroup.alpha, 0f, Time.unscaledDeltaTime * 2.5f);
                if (canvasGroup.alpha <= 0.01f)
                    Destroy(gameObject);
            }
        }
    }
}
