using System;
using System.Text.RegularExpressions;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif
using UltimoActo.Core;
using UltimoActo.Narrative;
using UltimoActo.Player;

namespace UltimoActo.UI
{
    public class DocumentUI : MonoBehaviour
    {
        public static DocumentUI Instance { get; set; }

        /// <summary>
        /// Evento disparado cada vez que se muestra un documento/evidencia: (docId, title, body, subtitle).
        /// Permite al Diario / Archivo de Evidencias (SharedEvidenceJournalManager) registrarlo automáticamente.
        /// </summary>
        public static event Action<string, string, string, string> OnDocumentDisplayed;

        [Header("Elementos de UI")]
        [SerializeField] private GameObject documentPanel;
        [SerializeField] private TextMeshProUGUI titleText;
        [SerializeField] private TextMeshProUGUI subtitleText;
        [SerializeField] private TextMeshProUGUI bodyText;
        [SerializeField] private TextMeshProUGUI closeHintText;

        private bool isOpen = false;
        private float openTime = -1f;
        public float LastClosedTime { get; private set; } = -1f;
        public int LastClosedFrame { get; private set; } = -1;
        private PlayerCameraLook playerCameraLook;
        private PlayerMovement playerMovement;

        private GameObject castPortraitFrame;
        private RawImage castPortraitImage;
        private TextMeshProUGUI castPortraitCaption;
        private bool styledWineTheme;
        private Vector2 origTitlePos, origTitleSize;
        private Vector2 origSubPos, origSubSize;
        private Vector2 origBodyPos, origBodySize;
        private bool capturedOrigMargins;

        public bool IsOpen => isOpen;

        private void Awake()
        {
            Instance = this;
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        private void Start()
        {
            playerCameraLook = FindFirstObjectByType<PlayerCameraLook>();
            playerMovement = FindFirstObjectByType<PlayerMovement>();

            EnsureReferences();

            if (documentPanel != null)
            {
                documentPanel.SetActive(false);
            }
        }

        private void EnsureReferences()
        {
            if (documentPanel == null)
            {
                var child = transform.Find("DocumentViewer_Panel");
                if (child != null) documentPanel = child.gameObject;
            }

            if (documentPanel != null)
            {
                if (titleText == null)
                    titleText = documentPanel.transform.Find("Card/TitleText")?.GetComponent<TextMeshProUGUI>();
                if (bodyText == null)
                    bodyText = documentPanel.transform.Find("Card/ContentText")?.GetComponent<TextMeshProUGUI>();
                if (closeHintText == null)
                    closeHintText = documentPanel.transform.Find("Card/CloseHintText")?.GetComponent<TextMeshProUGUI>();
            }
        }

        private void Update()
        {
            if (!isOpen) return;

            // Cooldown de 0.35s para evitar que la pulsación de [E] que abrió el documento lo cierre en el mismo instante
            if (Time.unscaledTime - openTime < 0.35f) return;

            bool closePressed = false;
#if ENABLE_INPUT_SYSTEM
            var keyboard = Keyboard.current;
            var mouse = Mouse.current;
            if (keyboard != null && (keyboard.escapeKey.wasPressedThisFrame || keyboard.eKey.wasPressedThisFrame || keyboard.spaceKey.wasPressedThisFrame))
            {
                closePressed = true;
            }
            else if (mouse != null && mouse.leftButton.wasPressedThisFrame)
            {
                closePressed = true;
            }
#else
            if (Input.GetKeyDown(KeyCode.Escape) || Input.GetKeyDown(KeyCode.E) || Input.GetKeyDown(KeyCode.Space) || Input.GetMouseButtonDown(0))
            {
                closePressed = true;
            }
#endif

            if (closePressed)
            {
                CloseDocument();
            }
        }

        public void OpenDocument(WorldDocument doc)
        {
            if (doc == null) return;
            ShowDocumentWithId(doc.Id, doc.Title, doc.Content, doc.Subtitle);
        }

        public void ShowDocument(string title, string body, string subtitle = "")
        {
            ShowDocumentWithId(title, title, body, subtitle);
        }

        public void ShowDocumentWithId(string docId, string title, string body, string subtitle = "", bool skipJournalRecord = false)
        {
            EnsureReferences();

            if (documentPanel == null)
            {
                Debug.LogWarning("[DocumentUI] No se encontró documentPanel asignado!");
                return;
            }

            isOpen = true;
            openTime = Time.unscaledTime;
            documentPanel.SetActive(true);
            documentPanel.transform.SetAsLastSibling();

            if (titleText != null) titleText.text = FormatMarkdownToRichText(title);
            if (subtitleText != null) subtitleText.text = FormatMarkdownToRichText(subtitle);
            if (bodyText != null) bodyText.text = FormatMarkdownToRichText(body);
            if (closeHintText != null) closeHintText.text = "Presiona [E] o [Esc] para cerrar";

            UpdateCastPortraitForClue(docId, title, subtitle, body);

            Debug.Log($"<color=cyan>[DocumentUI]</color> Abriendo documento en pantalla: {title}");

            // Sistema de noches: cada documento / secreto leído por primera vez cuenta como evidencia
            if (!skipJournalRecord && NightManager.Instance != null)
            {
                NightManager.Instance.RegisterEvidence(title);
            }

            if (!skipJournalRecord)
            {
                string effectiveId = string.IsNullOrEmpty(docId) ? title : docId;
                OnDocumentDisplayed?.Invoke(effectiveId, title, body, subtitle);
            }

            // Pausar rotación de cámara para leer cómodamente
            if (playerCameraLook != null)
            {
                playerCameraLook.SetCursorLock(false);
                playerCameraLook.enabled = false;
            }
            if (playerMovement != null)
            {
                playerMovement.enabled = false;
            }
        }

        public void CloseDocument()
        {
            if (!isOpen) return;

            isOpen = false;
            LastClosedFrame = Time.frameCount;
            LastClosedTime = Time.unscaledTime;

            if (documentPanel != null)
            {
                documentPanel.SetActive(false);
            }

            Debug.Log("<color=cyan>[DocumentUI]</color> Documento cerrado. Reanudando control.");

            // Si el Diario de Evidencias [J]/[TAB] sigue abierto debajo, no bloquear el cursor al cerrar el visor
            bool journalStillOpen = EvidenceJournalUI.Instance != null && EvidenceJournalUI.Instance.IsOpen;
            if (!journalStillOpen)
            {
                if (playerCameraLook != null)
                {
                    playerCameraLook.enabled = true;
                    playerCameraLook.SetCursorLock(true);
                }
                if (playerMovement != null)
                {
                    playerMovement.enabled = true;
                }
            }
            else
            {
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
            }
        }

        private void EnsureCastPortraitUI()
        {
            if (documentPanel == null) return;

            Transform card = documentPanel.transform.Find("Card");
            if (card == null) card = documentPanel.transform;

            // Aplicar fondo color vino elegante a todas las pistas y documentos para máximo contraste con letra blanca
            if (!styledWineTheme)
            {
                styledWineTheme = true;
                Color wineBg = new Color(0.18f, 0.045f, 0.065f, 0.97f);
                Image panelImg = documentPanel.GetComponent<Image>();
                if (panelImg != null && panelImg.color.a > 0.35f)
                    panelImg.color = new Color(0.06f, 0.015f, 0.025f, 0.88f);

                // Eliminar cualquier borde sólido heredado que tape la tarjeta en amarillo
                foreach (Transform ch in card)
                {
                    if (ch.name.Contains("Border") || ch.name.Contains("Frame"))
                    {
                        if (ch.name != "CastPortraitFrame")
                            Destroy(ch.gameObject);
                    }
                }

                Image cardImg = card.GetComponent<Image>();
                if (cardImg != null)
                {
                    cardImg.sprite = null;
                    cardImg.color = wineBg;
                }
                Outline cardOut = card.GetComponent<Outline>() ?? card.gameObject.AddComponent<Outline>();
                cardOut.effectColor = new Color(0.84f, 0.70f, 0.40f, 0.75f);
                cardOut.effectDistance = new Vector2(2f, -2f);

                if (titleText != null)
                {
                    titleText.color = new Color(0.94f, 0.80f, 0.46f, 1f);
                    titleText.textWrappingMode = TextWrappingModes.Normal;
                    titleText.enableAutoSizing = true;
                    titleText.fontSizeMin = 18f;
                    titleText.fontSizeMax = 28f;
                    titleText.rectTransform.anchoredPosition = new Vector2(0f, 246f);
                    titleText.rectTransform.sizeDelta = new Vector2(790f, 62f);
                }
                if (subtitleText != null)
                {
                    subtitleText.color = new Color(0.88f, 0.76f, 0.56f, 1f);
                    subtitleText.textWrappingMode = TextWrappingModes.Normal;
                    subtitleText.enableAutoSizing = true;
                    subtitleText.fontSizeMin = 13f;
                    subtitleText.fontSizeMax = 17f;
                    subtitleText.rectTransform.anchoredPosition = new Vector2(0f, 196f);
                    subtitleText.rectTransform.sizeDelta = new Vector2(790f, 36f);
                }
                if (bodyText != null)
                {
                    bodyText.color = new Color(0.98f, 0.95f, 0.90f, 1f);
                    bodyText.textWrappingMode = TextWrappingModes.Normal;
                    bodyText.enableAutoSizing = true;
                    bodyText.fontSizeMin = 12f;
                    bodyText.fontSizeMax = 18.5f;
                    bodyText.overflowMode = TextOverflowModes.Truncate;
                    bodyText.rectTransform.anchoredPosition = new Vector2(0f, -24f);
                    bodyText.rectTransform.sizeDelta = new Vector2(760f, 390f);
                }
                if (closeHintText != null)
                {
                    closeHintText.color = new Color(0.84f, 0.74f, 0.60f, 1f);
                    closeHintText.rectTransform.anchoredPosition = new Vector2(0f, -270f);
                    closeHintText.rectTransform.sizeDelta = new Vector2(780f, 34f);
                }
            }

            if (!capturedOrigMargins)
            {
                capturedOrigMargins = true;
                if (titleText != null) { origTitlePos = titleText.rectTransform.anchoredPosition; origTitleSize = titleText.rectTransform.sizeDelta; }
                if (subtitleText != null) { origSubPos = subtitleText.rectTransform.anchoredPosition; origSubSize = subtitleText.rectTransform.sizeDelta; }
                if (bodyText != null) { origBodyPos = bodyText.rectTransform.anchoredPosition; origBodySize = bodyText.rectTransform.sizeDelta; }
            }

            if (castPortraitFrame != null) return;

            castPortraitFrame = new GameObject("CastPortraitFrame");
            castPortraitFrame.transform.SetParent(card, false);
            RectTransform frt = castPortraitFrame.AddComponent<RectTransform>();
            frt.anchorMin = new Vector2(1f, 1f);
            frt.anchorMax = new Vector2(1f, 1f);
            frt.pivot = new Vector2(1f, 1f);
            frt.anchoredPosition = new Vector2(-24f, -24f);
            frt.sizeDelta = new Vector2(174f, 232f);
            frt.localRotation = Quaternion.Euler(0f, 0f, -2.2f);

            // Papel fotográfico envejecido de 1929
            Image frameBg = castPortraitFrame.AddComponent<Image>();
            frameBg.color = new Color(0.84f, 0.76f, 0.61f, 1f);
            frameBg.raycastTarget = false;

            GameObject innerDark = new GameObject("InnerMat");
            innerDark.transform.SetParent(castPortraitFrame.transform, false);
            RectTransform idrt = innerDark.AddComponent<RectTransform>();
            idrt.anchorMin = Vector2.zero;
            idrt.anchorMax = Vector2.one;
            idrt.offsetMin = new Vector2(5f, 40f);
            idrt.offsetMax = new Vector2(-5f, -6f);
            Image idImg = innerDark.AddComponent<Image>();
            idImg.color = new Color(0.14f, 0.10f, 0.08f, 1f);
            idImg.raycastTarget = false;

            GameObject imgObj = new GameObject("PortraitRaw");
            imgObj.transform.SetParent(innerDark.transform, false);
            RectTransform irt = imgObj.AddComponent<RectTransform>();
            irt.anchorMin = Vector2.zero;
            irt.anchorMax = Vector2.one;
            irt.offsetMin = new Vector2(2f, 2f);
            irt.offsetMax = new Vector2(-2f, -2f);
            castPortraitImage = imgObj.AddComponent<RawImage>();
            castPortraitImage.raycastTarget = false;

            // Viñeta cálida sepia envejecida sobre la foto
            GameObject vignette = new GameObject("SepiaVignette");
            vignette.transform.SetParent(innerDark.transform, false);
            RectTransform vrt = vignette.AddComponent<RectTransform>();
            vrt.anchorMin = Vector2.zero;
            vrt.anchorMax = Vector2.one;
            Image vImg = vignette.AddComponent<Image>();
            vImg.color = new Color(0.32f, 0.21f, 0.11f, 0.24f);
            vImg.raycastTarget = false;

            GameObject capObj = new GameObject("PortraitCaption");
            capObj.transform.SetParent(castPortraitFrame.transform, false);
            RectTransform crt = capObj.AddComponent<RectTransform>();
            crt.anchorMin = new Vector2(0f, 0f);
            crt.anchorMax = new Vector2(1f, 0f);
            crt.pivot = new Vector2(0.5f, 0f);
            crt.anchoredPosition = new Vector2(0f, 4f);
            crt.sizeDelta = new Vector2(-10f, 34f);
            castPortraitCaption = capObj.AddComponent<TextMeshProUGUI>();
            castPortraitCaption.fontSize = 11.5f;
            castPortraitCaption.color = new Color(0.18f, 0.10f, 0.07f, 1f);
            castPortraitCaption.fontStyle = FontStyles.Bold;
            castPortraitCaption.alignment = TextAlignmentOptions.Center;
            castPortraitCaption.raycastTarget = false;

            castPortraitFrame.SetActive(false);
        }

        private void ApplyTextRightMargin(bool reserveForPortrait)
        {
            const float reservePx = 200f;
            if (titleText != null)
            {
                titleText.rectTransform.sizeDelta = reserveForPortrait
                    ? new Vector2(Mathf.Max(320f, origTitleSize.x - reservePx), origTitleSize.y)
                    : origTitleSize;
                titleText.rectTransform.anchoredPosition = reserveForPortrait
                    ? new Vector2(origTitlePos.x - reservePx * 0.5f, origTitlePos.y)
                    : origTitlePos;
            }
            if (subtitleText != null)
            {
                subtitleText.rectTransform.sizeDelta = reserveForPortrait
                    ? new Vector2(Mathf.Max(320f, origSubSize.x - reservePx), origSubSize.y)
                    : origSubSize;
                subtitleText.rectTransform.anchoredPosition = reserveForPortrait
                    ? new Vector2(origSubPos.x - reservePx * 0.5f, origSubPos.y)
                    : origSubPos;
            }
            if (bodyText != null)
            {
                bodyText.rectTransform.sizeDelta = reserveForPortrait
                    ? new Vector2(Mathf.Max(320f, origBodySize.x - reservePx), origBodySize.y)
                    : origBodySize;
                bodyText.rectTransform.anchoredPosition = reserveForPortrait
                    ? new Vector2(origBodyPos.x - reservePx * 0.5f, origBodyPos.y)
                    : origBodyPos;
            }
        }

        private void UpdateCastPortraitForClue(string docId, string title, string subtitle, string body)
        {
            EnsureCastPortraitUI();
            if (castPortraitFrame == null || castPortraitImage == null) return;

            string header = $"{docId} {title} {subtitle}".ToLowerInvariant();
            string full = $"{header} {body}".ToLowerInvariant();

            string resPath = null;
            string caption = null;

            // Prioridad: coincidencia en título/subtítulo/id, luego en cuerpo
            if (header.Contains("mara"))
            {
                resPath = "Portraits/Concept_Mara_Bell";
                caption = "Mara Bell\n(Solista)";
            }
            else if (header.Contains("elena") || header.Contains("vesper"))
            {
                resPath = "Portraits/Concept_Elena_Vesper";
                caption = "Elena Vesper\n(Primera Bailarina)";
            }
            else if (header.Contains("isadora") || header.Contains("directora vale"))
            {
                resPath = "Portraits/Concept_Isadora_Vale";
                caption = "Isadora Vale\n(Directora Artística)";
            }
            else if (full.Contains("mara bell"))
            {
                resPath = "Portraits/Concept_Mara_Bell";
                caption = "Mara Bell\n(Solista)";
            }
            else if (full.Contains("elena vesper"))
            {
                resPath = "Portraits/Concept_Elena_Vesper";
                caption = "Elena Vesper\n(Primera Bailarina)";
            }
            else if (full.Contains("isadora vale"))
            {
                resPath = "Portraits/Concept_Isadora_Vale";
                caption = "Isadora Vale\n(Directora Artística)";
            }

            if (resPath != null)
            {
                Texture2D tex = Resources.Load<Texture2D>(resPath);
                if (tex != null)
                {
                    castPortraitImage.texture = tex;
                    if (resPath.Contains("Mara"))
                        castPortraitImage.uvRect = new Rect(0.39f, 0.48f, 0.22f, 0.48f);
                    else if (resPath.Contains("Isadora"))
                        castPortraitImage.uvRect = new Rect(0.14f, 0.48f, 0.22f, 0.48f);
                    else
                        castPortraitImage.uvRect = new Rect(0.17f, 0.42f, 0.27f, 0.46f);
                    castPortraitImage.color = new Color(0.88f, 0.75f, 0.56f, 1f); // Tinte sepia envejecido
                    if (castPortraitCaption != null) castPortraitCaption.text = caption;
                    castPortraitFrame.SetActive(true);
                    ApplyTextRightMargin(true);
                    return;
                }
            }

            castPortraitFrame.SetActive(false);
            ApplyTextRightMargin(false);
        }

        private static string FormatMarkdownToRichText(string input)
        {
            if (string.IsNullOrEmpty(input)) return input;
            string s = Regex.Replace(input, @"\*\*(.+?)\*\*", "<b>$1</b>");
            s = Regex.Replace(s, @"\*(.+?)\*", "<i>$1</i>");
            return s;
        }
    }
}
