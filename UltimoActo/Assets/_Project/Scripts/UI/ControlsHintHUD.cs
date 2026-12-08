using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace UltimoActo.UI
{
    /// <summary>
    /// Muestra un cuadro compacto y elegante en la esquina inferior derecha
    /// con las teclas principales del juego (linterna, coleccionables/diario, interacción, época, etc.).
    /// Se puede minimizar/expandir con [H].
    /// </summary>
    public class ControlsHintHUD : MonoBehaviour
    {
        public static ControlsHintHUD Instance { get; private set; }

        private GameObject fullCard;
        private GameObject compactPill;
        private bool isExpanded = true;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void AutoBootstrap()
        {
            if (SceneManager.GetActiveScene().name == "MainMenu") return;
            if (Instance != null) return;

            GameObject go = new GameObject("ControlsHintHUD");
            go.AddComponent<ControlsHintHUD>();
        }

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            Instance = this;
            BuildUI();
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        private void Update()
        {
            bool toggle = false;
#if ENABLE_INPUT_SYSTEM
            if (Keyboard.current != null && Keyboard.current.hKey.wasPressedThisFrame)
                toggle = true;
#else
            if (Input.GetKeyDown(KeyCode.H))
                toggle = true;
#endif
            if (toggle)
            {
                isExpanded = !isExpanded;
                if (fullCard != null) fullCard.SetActive(isExpanded);
                if (compactPill != null) compactPill.SetActive(!isExpanded);
            }
        }

        private void BuildUI()
        {
            Canvas canvas = gameObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 45;

            CanvasScaler scaler = gameObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;

            // Tarjeta completa abajo a la derecha
            fullCard = new GameObject("ControlsCard");
            fullCard.transform.SetParent(transform, false);
            RectTransform rt = fullCard.AddComponent<RectTransform>();
            rt.anchorMin = new Vector2(1f, 0f);
            rt.anchorMax = new Vector2(1f, 0f);
            rt.pivot = new Vector2(1f, 0f);
            rt.anchoredPosition = new Vector2(-22f, 22f);
            rt.sizeDelta = new Vector2(315f, 198f);

            Image bg = fullCard.AddComponent<Image>();
            bg.color = new Color(0.16f, 0.04f, 0.06f, 0.90f);
            bg.raycastTarget = false;

            Outline cOut = fullCard.AddComponent<Outline>();
            cOut.effectColor = new Color(0.84f, 0.70f, 0.40f, 0.65f);
            cOut.effectDistance = new Vector2(1.5f, -1.5f);

            GameObject txtObj = new GameObject("ControlsText");
            txtObj.transform.SetParent(fullCard.transform, false);
            RectTransform trt = txtObj.AddComponent<RectTransform>();
            trt.anchorMin = Vector2.zero;
            trt.anchorMax = Vector2.one;
            trt.offsetMin = new Vector2(14f, 10f);
            trt.offsetMax = new Vector2(-14f, -10f);

            TextMeshProUGUI tmp = txtObj.AddComponent<TextMeshProUGUI>();
            tmp.fontSize = 14f;
            tmp.color = new Color(0.95f, 0.91f, 0.82f, 1f);
            tmp.alignment = TextAlignmentOptions.TopLeft;
            tmp.raycastTarget = false;
            tmp.text =
                "<b><color=#D8B468>CONTROLES</color></b>  <size=11><color=#9E9585>[H] Ocultar</color></size>\n" +
                "<color=#D8B468>[F]</color>  Linterna (Encender / Apagar)\n" +
                "<color=#D8B468>[J / Tab]</color>  Coleccionables y Diario\n" +
                "<color=#D8B468>[E]</color>  Interactuar / Leer pistas\n" +
                "<color=#D8B468>[Q]</color>  Alternar Época (1929 / Ruinas)\n" +
                "<color=#D8B468>[M]</color>  Mapa  ·  <color=#D8B468>[V]</color> Voz  ·  <color=#D8B468>[Esc]</color> Pausa";

            // Píldora mínima cuando se oculta con [H]
            compactPill = new GameObject("ControlsPill");
            compactPill.transform.SetParent(transform, false);
            RectTransform prt = compactPill.AddComponent<RectTransform>();
            prt.anchorMin = new Vector2(1f, 0f);
            prt.anchorMax = new Vector2(1f, 0f);
            prt.pivot = new Vector2(1f, 0f);
            prt.anchoredPosition = new Vector2(-22f, 22f);
            prt.sizeDelta = new Vector2(150f, 34f);

            Image pBg = compactPill.AddComponent<Image>();
            pBg.color = new Color(0.055f, 0.048f, 0.045f, 0.78f);
            pBg.raycastTarget = false;

            GameObject pTxtObj = new GameObject("PillText");
            pTxtObj.transform.SetParent(compactPill.transform, false);
            RectTransform ptrt = pTxtObj.AddComponent<RectTransform>();
            ptrt.anchorMin = Vector2.zero;
            ptrt.anchorMax = Vector2.one;
            TextMeshProUGUI pTmp = pTxtObj.AddComponent<TextMeshProUGUI>();
            pTmp.fontSize = 13f;
            pTmp.color = new Color(0.85f, 0.71f, 0.41f, 1f);
            pTmp.alignment = TextAlignmentOptions.Center;
            pTmp.raycastTarget = false;
            pTmp.text = "[H] Controles";

            compactPill.SetActive(false);
        }
    }
}
