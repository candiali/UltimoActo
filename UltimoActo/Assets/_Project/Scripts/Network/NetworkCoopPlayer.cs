using System;
using System.Collections.Generic;
using UnityEngine;
#if ULTIMOACTO_NETCODE
using Unity.Collections;
using Unity.Netcode;
#endif
using UltimoActo.Core;
using UltimoActo.Interaction;
using UltimoActo.Player;
using UltimoActo.UI;

namespace UltimoActo.Network
{
    /// <summary>
    /// Paso 3 — Jugador en red:
    /// - Controla que movimiento (PlayerMovement), cámara (PlayerCameraLook, Camera, AudioListener)
    ///   e interacción (PlayerInteraction) estén activos SOLO para el dueño (IsOwner).
    /// - Sincroniza posición/rotación (junto con ClientNetworkTransform), inclinación vertical (pitch)
    ///   de la mirada, estado de la linterna (encendida/apagada y haz visible para el otro jugador),
    ///   y la época asignada al jugador (EraVisualManager.SetEra: Host = Glory1929, Client = Ruins).
    /// - Construye para el jugador remoto una silueta/presencia temporal acorde a su época
    ///   (usa los modelos 3D PF_Protagonista_A / PF_Protagonista_B o una silueta estilizada de época
    ///   con farol/linterna visible a través de los tiempos).
    /// </summary>
#if ULTIMOACTO_NETCODE
    public class NetworkCoopPlayer : NetworkBehaviour
#else
    public class NetworkCoopPlayer : MonoBehaviour
#endif
    {
        public static NetworkCoopPlayer LocalPlayer { get; private set; }
        public static NetworkCoopPlayer RemotePlayer { get; private set; }
        public static readonly List<NetworkCoopPlayer> ActivePlayers = new List<NetworkCoopPlayer>();

        [Header("Referencias del Jugador")]
        [SerializeField] private CharacterController characterController;
        [SerializeField] private PlayerMovement playerMovement;
        [SerializeField] private PlayerCameraLook playerCameraLook;
        [SerializeField] private PlayerInteraction playerInteraction;
        [SerializeField] private FlashlightController localFlashlight;
        [SerializeField] private Camera firstPersonCamera;
        [SerializeField] private AudioListener audioListener;
        [SerializeField] private PlayerEraAssigner eraAssigner;

        // Visuales de Sombra Temporal para cuando este objeto representa al OTRO jugador (remoto)
        // Jugador 1 (1929) = Concept_Protagonista_A | Jugador 2 (Ruinas) = Concept_Protagonista_B
        private GameObject remotePresenceRoot;
        private GameObject shadowRigProtagonistaA;
        private GameObject shadowRigProtagonistaB;
        private Transform remoteHeadLightPivot;
        private Transform headPivotA;
        private Transform headPivotB;
        private Transform legLeftPivotA;
        private Transform legRightPivotA;
        private Transform coatPanelLeftA;
        private Transform coatPanelRightA;
        private Transform leftArmNotebookPivotA;
        private Transform legLeftPivotB;
        private Transform legRightPivotB;
        private Transform leftArmPivotB;
        private Transform scarfTailPivotB;
        private Transform floorShadowPoolTransform;
        private Transform floorRippleRingTransform;
        private TextMesh floatingShadowLabel;

        private Light remoteSpotLight;
        private Light remoteCloseFillLight;
        private Light remoteAuraLight;
        private Material shadowCoreMatA;
        private Material shadowAccentMatA;
        private Material shadowCoreMatB;
        private Material shadowAccentMatB;
        private Material floorShadowPoolMat;

        private Vector3 lastFrameWorldPos;
        private float walkCyclePhase;
        private float smoothedMoveSpeed;

        // Estado cacheado accesible tanto con Netcode como en simulación local
        private EraVisual assignedEra = EraVisual.Glory1929;
        private bool flashlightActive = true;
        private float syncedCameraPitch = 0f;
        private string syncedDisplayName = "Investigador";
        private bool isSimulatedPreviewPartner = false;

#if ULTIMOACTO_NETCODE
        private readonly NetworkVariable<int> netAssignedEra = new NetworkVariable<int>(
            (int)EraVisual.Glory1929,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Owner);

        private readonly NetworkVariable<bool> netFlashlightOn = new NetworkVariable<bool>(
            true,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Owner);

        private readonly NetworkVariable<float> netCameraPitch = new NetworkVariable<float>(
            0f,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Owner);

        private readonly NetworkVariable<FixedString64Bytes> netPlayerName = new NetworkVariable<FixedString64Bytes>(
            new FixedString64Bytes("Investigador"),
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Owner);
#endif

        public EraVisual AssignedEra => assignedEra;
        public bool IsFlashlightActive => flashlightActive;
        public float SyncedCameraPitch => syncedCameraPitch;
        public string DisplayName => syncedDisplayName;
        public bool IsSimulatedPreview => isSimulatedPreviewPartner;

        // Interpolación suave para telemetría recibida por CustomMessagingManager
        private bool isNetworkRemotePeer = false;
        private Vector3 targetRemotePos;
        private Quaternion targetRemoteRot = Quaternion.identity;
        private bool hasRemotePoseSample = false;

        public bool IsLocalControlled
        {
            get
            {
                if (isSimulatedPreviewPartner || isNetworkRemotePeer) return false;
#if ULTIMOACTO_NETCODE
                if (NetworkManager.Singleton != null && NetworkManager.Singleton.IsListening && IsSpawned)
                {
                    return IsOwner;
                }
#endif
                return true;
            }
        }

        private void Awake()
        {
            CacheComponents();
            if (!ActivePlayers.Contains(this))
            {
                ActivePlayers.Add(this);
            }
        }

        private void Start()
        {
            if (isSimulatedPreviewPartner)
            {
                return;
            }

#if ULTIMOACTO_NETCODE
            if (NetworkManager.Singleton != null && NetworkManager.Singleton.IsListening && IsSpawned)
            {
                return;
            }
#endif
            // Modo solitario o antes de iniciar sesión Netcode: somos el jugador local
            ConfigureAsLocalOwner();
        }

#if ULTIMOACTO_NETCODE
        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();
            CacheComponents();

            netAssignedEra.OnValueChanged += OnNetEraChanged;
            netFlashlightOn.OnValueChanged += OnNetFlashlightChanged;
            netCameraPitch.OnValueChanged += OnNetPitchChanged;
            netPlayerName.OnValueChanged += OnNetNameChanged;

            if (IsOwner)
            {
                ConfigureAsLocalOwner();

                EraVisual myEra = (NetworkManager.Singleton != null && !NetworkManager.Singleton.IsHost && NetworkManager.Singleton.IsClient)
                    ? EraVisual.Ruins
                    : EraVisual.Glory1929;

                assignedEra = myEra;
                netAssignedEra.Value = (int)myEra;

                string pName = LanSessionManager.Instance != null
                    ? LanSessionManager.Instance.LocalPlayerName
                    : (myEra == EraVisual.Glory1929 ? "Investigador (1929)" : "Investigador (Ruinas)");
                syncedDisplayName = pName;
                netPlayerName.Value = new FixedString64Bytes(pName);

                bool flOn = localFlashlight != null ? (localFlashlight.HasFlashlight && localFlashlight.IsOn) : true;
                flashlightActive = flOn;
                netFlashlightOn.Value = flOn;

                if (EraVisualManager.Instance != null)
                {
                    EraVisualManager.Instance.SetEra(myEra, true);
                }
            }
            else
            {
                assignedEra = (EraVisual)netAssignedEra.Value;
                flashlightActive = netFlashlightOn.Value;
                syncedCameraPitch = netCameraPitch.Value;
                syncedDisplayName = netPlayerName.Value.ToString();

                ConfigureAsRemotePeer();
            }
        }

        public override void OnNetworkDespawn()
        {
            netAssignedEra.OnValueChanged -= OnNetEraChanged;
            netFlashlightOn.OnValueChanged -= OnNetFlashlightChanged;
            netCameraPitch.OnValueChanged -= OnNetPitchChanged;
            netPlayerName.OnValueChanged -= OnNetNameChanged;

            if (RemotePlayer == this) RemotePlayer = null;
            if (LocalPlayer == this) LocalPlayer = null;
            base.OnNetworkDespawn();
        }

        private void OnNetEraChanged(int prev, int current)
        {
            assignedEra = (EraVisual)current;
            ApplyRemoteEraStyling();
        }

        private void OnNetFlashlightChanged(bool prev, bool current)
        {
            flashlightActive = current;
            ApplyRemoteFlashlightState();
        }

        private void OnNetPitchChanged(float prev, float current)
        {
            syncedCameraPitch = current;
        }

        private void OnNetNameChanged(FixedString64Bytes prev, FixedString64Bytes current)
        {
            syncedDisplayName = current.ToString();
        }
#endif

        private void OnDestroy()
        {
            ActivePlayers.Remove(this);
            if (RemotePlayer == this) RemotePlayer = null;
            if (LocalPlayer == this) LocalPlayer = null;
        }

        private void CacheComponents()
        {
            if (characterController == null) characterController = GetComponent<CharacterController>();
            if (playerMovement == null) playerMovement = GetComponent<PlayerMovement>();
            if (playerCameraLook == null) playerCameraLook = GetComponent<PlayerCameraLook>();
            if (playerInteraction == null) playerInteraction = GetComponent<PlayerInteraction>();
            if (eraAssigner == null) eraAssigner = GetComponent<PlayerEraAssigner>();
            if (firstPersonCamera == null) firstPersonCamera = GetComponentInChildren<Camera>(true);
            if (audioListener == null) audioListener = GetComponentInChildren<AudioListener>(true);
            if (localFlashlight == null) localFlashlight = GetComponentInChildren<FlashlightController>(true);
        }

        /// <summary>
        /// Activa movimiento, cámara, audio e interacción para el dueño de este jugador
        /// y vincula la UI de interacción, el mapa y el NightManager a este jugador local.
        /// </summary>
        public void ConfigureAsLocalOwner()
        {
            CacheComponents();
            LocalPlayer = this;
            gameObject.tag = "Player";

            if (characterController != null) characterController.enabled = true;
            if (playerMovement != null) playerMovement.enabled = true;
            if (playerCameraLook != null) playerCameraLook.enabled = true;
            if (playerInteraction != null) playerInteraction.enabled = true;

            if (firstPersonCamera != null)
            {
                firstPersonCamera.enabled = true;
                firstPersonCamera.gameObject.tag = "MainCamera";
            }
            if (audioListener != null)
            {
                audioListener.enabled = true;
            }
            if (localFlashlight != null)
            {
                localFlashlight.enabled = true;
            }

            if (remotePresenceRoot != null)
            {
                remotePresenceRoot.SetActive(false);
            }

            // Determinar época correspondiente al jugador local
            EraVisual targetEra = EraVisual.Glory1929;
            if (LanSessionManager.Instance != null && LanSessionManager.Instance.CurrentMode == LanSessionMode.Client)
            {
                targetEra = EraVisual.Ruins;
            }
            assignedEra = targetEra;

            if (eraAssigner != null)
            {
                eraAssigner.SetEra(targetEra);
            }
            else if (EraVisualManager.Instance != null)
            {
                EraVisualManager.Instance.SetEra(targetEra, false);
            }

            syncedDisplayName = LanSessionManager.Instance != null
                ? LanSessionManager.Instance.LocalPlayerName
                : (targetEra == EraVisual.Glory1929 ? "Investigador (1929)" : "Investigador (Ruinas)");

            RebindLocalSceneSystems();
        }

        /// <summary>
        /// Desactiva cámara local, movimiento e input de este objeto porque pertenece al OTRO jugador,
        /// y activa su silueta/presencia de época y su linterna sincronizada visible en nuestro mundo.
        /// </summary>
        public void ConfigureAsRemotePeer()
        {
            CacheComponents();
            RemotePlayer = this;

            // Evitar que FindGameObjectWithTag("Player") confunda al compañero remoto con el jugador local
            gameObject.tag = "Untagged";

            if (playerMovement != null) playerMovement.enabled = false;
            if (playerCameraLook != null) playerCameraLook.enabled = false;
            if (playerInteraction != null) playerInteraction.enabled = false;
            if (characterController != null) characterController.enabled = false;

            if (firstPersonCamera != null)
            {
                firstPersonCamera.enabled = false;
                firstPersonCamera.gameObject.tag = "Untagged";
            }
            if (audioListener != null)
            {
                audioListener.enabled = false;
            }
            if (localFlashlight != null)
            {
                localFlashlight.enabled = false;
                Light[] localLights = localFlashlight.GetComponentsInChildren<Light>(true);
                for (int i = 0; i < localLights.Length; i++)
                {
                    if (localLights[i] != null) localLights[i].enabled = false;
                }
            }

            EnsureRemotePresenceBuilt();
            if (remotePresenceRoot != null)
            {
                remotePresenceRoot.SetActive(true);
            }

            ApplyRemoteEraStyling();
            ApplyRemoteFlashlightState();
        }

        /// <summary>
        /// Crea o configura un compañero simulado (para probar la silueta, la linterna cruzada entre épocas
        /// y el indicador de posición en un solo equipo con [F2]).
        /// </summary>
        public void ConfigureAsSimulatedPreviewPartner(EraVisual partnerEra, string partnerName)
        {
            isSimulatedPreviewPartner = true;
            isNetworkRemotePeer = false;
            assignedEra = partnerEra;
            syncedDisplayName = partnerName;
            flashlightActive = true;
            ConfigureAsRemotePeer();
        }

        public void ApplyLiveNetworkTelemetry(
            Vector3 worldPos,
            float yawDegrees,
            float pitchDegrees,
            bool isFlashlightOn,
            EraVisual peerEra,
            string peerName)
        {
            if (!isNetworkRemotePeer)
            {
                isNetworkRemotePeer = true;
                isSimulatedPreviewPartner = false;
                ConfigureAsRemotePeer();
            }

            targetRemotePos = worldPos;
            targetRemoteRot = Quaternion.Euler(0f, yawDegrees, 0f);
            if (!hasRemotePoseSample)
            {
                hasRemotePoseSample = true;
                transform.SetPositionAndRotation(targetRemotePos, targetRemoteRot);
            }

            syncedCameraPitch = pitchDegrees;

            bool needRestyle = false;
            if (!string.IsNullOrEmpty(peerName) && syncedDisplayName != peerName)
            {
                syncedDisplayName = peerName;
                needRestyle = true;
            }

            if (assignedEra != peerEra)
            {
                assignedEra = peerEra;
                needRestyle = true;
            }

            if (needRestyle)
            {
                ApplyRemoteEraStyling();
            }

            if (flashlightActive != isFlashlightOn)
            {
                flashlightActive = isFlashlightOn;
                ApplyRemoteFlashlightState();
            }
        }

        private void RebindLocalSceneSystems()
        {
            InteractionUI ui = FindFirstObjectByType<InteractionUI>();
            if (ui != null && playerInteraction != null)
            {
                ui.BindToPlayerInteraction(playerInteraction);
            }

            AcademyMapUI map = FindFirstObjectByType<AcademyMapUI>();
            if (map != null)
            {
                map.BindLocalPlayer(transform, firstPersonCamera != null ? firstPersonCamera.transform : transform, GetComponent<SimpleInventory>());
            }
        }

        private void Update()
        {
            if (IsLocalControlled)
            {
                UpdateLocalOwnerState();
            }
            else
            {
                UpdateRemotePeerVisuals();
            }
        }

        private void UpdateLocalOwnerState()
        {
            if (EraVisualManager.Instance != null)
            {
                assignedEra = EraVisualManager.Instance.CurrentEra;
            }

            if (localFlashlight == null && FlashlightController.Instance != null)
            {
                localFlashlight = FlashlightController.Instance;
            }

            bool flNow = localFlashlight != null && localFlashlight.HasFlashlight && localFlashlight.IsOn && localFlashlight.Battery > 0f;
            float pitchNow = 0f;
            if (firstPersonCamera != null)
            {
                float rawX = firstPersonCamera.transform.localEulerAngles.x;
                pitchNow = rawX > 180f ? rawX - 360f : rawX;
            }

            flashlightActive = flNow;
            syncedCameraPitch = pitchNow;

#if ULTIMOACTO_NETCODE
            if (NetworkManager.Singleton != null && NetworkManager.Singleton.IsListening && IsSpawned && IsOwner)
            {
                if (netAssignedEra.Value != (int)assignedEra)
                {
                    netAssignedEra.Value = (int)assignedEra;
                }
                if (netFlashlightOn.Value != flNow)
                {
                    netFlashlightOn.Value = flNow;
                }
                if (Mathf.Abs(netCameraPitch.Value - pitchNow) > 0.4f)
                {
                    netCameraPitch.Value = pitchNow;
                }
            }
#endif
        }

        private void UpdateRemotePeerVisuals()
        {
            if (isNetworkRemotePeer && hasRemotePoseSample)
            {
                float dist = Vector3.Distance(transform.position, targetRemotePos);
                if (dist > 8.0f)
                {
                    transform.SetPositionAndRotation(targetRemotePos, targetRemoteRot);
                }
                else
                {
                    transform.position = Vector3.Lerp(transform.position, targetRemotePos, Time.deltaTime * 16f);
                    transform.rotation = Quaternion.Slerp(transform.rotation, targetRemoteRot, Time.deltaTime * 18f);
                }
            }

            // Calcular velocidad horizontal real para animar los pasos de la sombra de Protagonista A / B
            Vector3 horizontalDelta = transform.position - lastFrameWorldPos;
            horizontalDelta.y = 0f;
            float instantSpeed = Time.deltaTime > 0.0001f ? (horizontalDelta.magnitude / Time.deltaTime) : 0f;
            lastFrameWorldPos = transform.position;
            smoothedMoveSpeed = Mathf.Lerp(smoothedMoveSpeed, Mathf.Clamp(instantSpeed, 0f, 6f), Time.deltaTime * 10f);

            float strideFactor = Mathf.Clamp01(smoothedMoveSpeed / 2.6f);
            if (strideFactor > 0.04f)
            {
                walkCyclePhase += Time.deltaTime * (4.5f + smoothedMoveSpeed * 1.45f);
            }
            else
            {
                walkCyclePhase += Time.deltaTime * 1.6f; // Respiración suave en reposo
            }

            float legSwing = Mathf.Sin(walkCyclePhase) * 26f * strideFactor;
            float armSwing = -Mathf.Sin(walkCyclePhase) * 16f * strideFactor;
            float stepBob = Mathf.Abs(Mathf.Cos(walkCyclePhase)) * 0.032f * strideFactor;
            float breathSway = Mathf.Sin(Time.time * 2.1f) * 2.2f;

            // Animar Sombra de Concept_Protagonista_A (Jugador Principal — 1929: Abrigo largo, falda plisada, cuaderno y bolso)
            if (legLeftPivotA != null) legLeftPivotA.localRotation = Quaternion.Euler(legSwing, 0f, 0f);
            if (legRightPivotA != null) legRightPivotA.localRotation = Quaternion.Euler(-legSwing, 0f, 0f);
            if (coatPanelLeftA != null) coatPanelLeftA.localRotation = Quaternion.Euler(legSwing * 0.45f, 0f, 3f + strideFactor * 2f);
            if (coatPanelRightA != null) coatPanelRightA.localRotation = Quaternion.Euler(-legSwing * 0.45f, 0f, -3f - strideFactor * 2f);
            if (leftArmNotebookPivotA != null)
            {
                leftArmNotebookPivotA.localRotation = Quaternion.Euler(armSwing * 0.35f + breathSway * 0.5f, 0f, 0f);
            }
            if (headPivotA != null)
            {
                headPivotA.localRotation = Quaternion.Euler(Mathf.Clamp(syncedCameraPitch * 0.55f, -28f, 28f), breathSway * 0.4f, 0f);
            }

            // Animar Sombra de Concept_Protagonista_B (Segundo Jugador — Ruinas: Boina, bufanda, chaqueta corta y pantalones)
            if (legLeftPivotB != null) legLeftPivotB.localRotation = Quaternion.Euler(legSwing, 0f, 0f);
            if (legRightPivotB != null) legRightPivotB.localRotation = Quaternion.Euler(-legSwing, 0f, 0f);
            if (leftArmPivotB != null) leftArmPivotB.localRotation = Quaternion.Euler(armSwing, 0f, 6f);
            if (scarfTailPivotB != null)
            {
                scarfTailPivotB.localRotation = Quaternion.Euler(Mathf.Abs(legSwing) * 0.35f + breathSway, 0f, Mathf.Sin(walkCyclePhase) * 4f * strideFactor);
            }
            if (headPivotB != null)
            {
                headPivotB.localRotation = Quaternion.Euler(Mathf.Clamp(syncedCameraPitch * 0.55f, -28f, 28f), -breathSway * 0.4f, 0f);
            }

            if (remotePresenceRoot != null)
            {
                remotePresenceRoot.transform.localPosition = new Vector3(0f, stepBob, 0f);
            }

            if (remoteHeadLightPivot != null)
            {
                remoteHeadLightPivot.localRotation = Quaternion.Euler(syncedCameraPitch, 0f, 0f);
            }

            // Pulso de la sombra proyectada en el suelo y del aura temporal
            float pulse = 0.88f + 0.12f * Mathf.Sin(Time.time * 2.6f);
            if (remoteAuraLight != null)
            {
                remoteAuraLight.intensity = 1.85f * pulse;
            }
            if (floorRippleRingTransform != null)
            {
                float ringScale = 0.86f + 0.08f * Mathf.Sin(Time.time * 2.2f);
                floorRippleRingTransform.localScale = new Vector3(ringScale, 0.012f, ringScale);
            }

            // Orientar etiqueta flotante de la sombra hacia la cámara local
            if (floatingShadowLabel != null && Camera.main != null)
            {
                Vector3 toCam = floatingShadowLabel.transform.position - Camera.main.transform.position;
                toCam.y = 0f;
                if (toCam.sqrMagnitude > 0.01f)
                {
                    floatingShadowLabel.transform.rotation = Quaternion.LookRotation(toCam.normalized, Vector3.up);
                }
            }
        }

        private void EnsureRemotePresenceBuilt()
        {
            if (remotePresenceRoot != null) return;

            lastFrameWorldPos = transform.position;
            remotePresenceRoot = new GameObject("RemoteTemporalShadow_Root");
            remotePresenceRoot.transform.SetParent(transform, false);
            remotePresenceRoot.transform.localPosition = Vector3.zero;
            remotePresenceRoot.transform.localRotation = Quaternion.identity;
            remotePresenceRoot.layer = 0;

            Shader litShader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");

            // Materiales de SOMBRA para Concept_Protagonista_A (Jugador Principal — 1929):
            // Núcleo de sombra negra profunda (#07060A) con contorno ámbar-dorado tenue para verse como una sombra viva
            shadowCoreMatA = CreateShadowMaterial(
                litShader,
                new Color(0.04f, 0.035f, 0.05f, 1f),
                new Color(0.36f, 0.25f, 0.10f) * 0.85f,
                0.22f);

            shadowAccentMatA = CreateShadowMaterial(
                litShader,
                new Color(0.11f, 0.09f, 0.08f, 1f),
                new Color(0.74f, 0.54f, 0.22f) * 0.95f,
                0.38f);

            // Materiales de SOMBRA para Concept_Protagonista_B (Segundo Jugador — Ruinas):
            // Núcleo de sombra obsidiana-azulada (#05070C) con contorno azul-plata lunar tenue
            shadowCoreMatB = CreateShadowMaterial(
                litShader,
                new Color(0.035f, 0.045f, 0.065f, 1f),
                new Color(0.14f, 0.28f, 0.46f) * 0.85f,
                0.22f);

            shadowAccentMatB = CreateShadowMaterial(
                litShader,
                new Color(0.08f, 0.11f, 0.15f, 1f),
                new Color(0.38f, 0.64f, 0.92f) * 0.95f,
                0.38f);

            floorShadowPoolMat = CreateShadowMaterial(
                litShader,
                new Color(0.02f, 0.02f, 0.03f, 1f),
                new Color(0.08f, 0.07f, 0.09f),
                0.08f);

            // 1. Sombra proyectada en el suelo bajo los pies + anillo de resonancia temporal
            GameObject poolObj = CreateSilhouettePart("ProjectedFloorShadowPool", PrimitiveType.Cylinder, remotePresenceRoot.transform,
                new Vector3(0f, 0.015f, -0.06f), new Vector3(0.76f, 0.008f, 0.92f), Quaternion.identity, floorShadowPoolMat);
            floorShadowPoolTransform = poolObj.transform;

            GameObject ringObj = CreateSilhouettePart("TemporalShadowRippleRing", PrimitiveType.Cylinder, remotePresenceRoot.transform,
                new Vector3(0f, 0.024f, 0f), new Vector3(0.88f, 0.012f, 0.88f), Quaternion.identity, shadowAccentMatA);
            floorRippleRingTransform = ringObj.transform;

            // 2. Construir Sombra del Jugador 1: Concept_Protagonista_A (1929)
            BuildProtagonistaAShadowRig();

            // 3. Construir Sombra del Jugador 2: Concept_Protagonista_B (Ruinas)
            BuildProtagonistaBShadowRig();

            // 4. Pivote compartido del brazo derecho con linterna y haz de luz sincronizado con el pitch de su cámara
            GameObject pivotObj = new GameObject("RemoteFlashlight_PitchPivot");
            pivotObj.transform.SetParent(remotePresenceRoot.transform, false);
            pivotObj.transform.localPosition = new Vector3(0.21f, 1.32f, 0.14f);
            remoteHeadLightPivot = pivotObj.transform;

            // Brazo derecho en sombra sosteniendo la linterna
            CreateSilhouettePart("RightUpperArm_Shadow", PrimitiveType.Capsule, remoteHeadLightPivot,
                new Vector3(0.01f, 0.02f, -0.08f), new Vector3(0.095f, 0.16f, 0.095f), Quaternion.Euler(52f, 0f, 0f), shadowCoreMatA);
            CreateSilhouettePart("RightForearm_Shadow", PrimitiveType.Capsule, remoteHeadLightPivot,
                new Vector3(0.0f, -0.04f, 0.06f), new Vector3(0.085f, 0.15f, 0.085f), Quaternion.Euler(84f, 0f, 0f), shadowCoreMatA);

            // Linterna cilíndrica de latón
            CreateSilhouettePart("BrassFlashlight_Cylinder", PrimitiveType.Cylinder, remoteHeadLightPivot,
                new Vector3(0f, -0.03f, 0.20f), new Vector3(0.065f, 0.12f, 0.065f), Quaternion.Euler(90f, 0f, 0f), shadowAccentMatA);

            // Haz de luz Spot del otro jugador
            GameObject spotObj = new GameObject("RemotePlayer_SpotLight");
            spotObj.transform.SetParent(remoteHeadLightPivot, false);
            spotObj.transform.localPosition = new Vector3(0f, -0.03f, 0.30f);
            spotObj.transform.localRotation = Quaternion.identity;

            remoteSpotLight = spotObj.AddComponent<Light>();
            remoteSpotLight.type = LightType.Spot;
            remoteSpotLight.range = 40f;
            remoteSpotLight.spotAngle = 64f;
            remoteSpotLight.innerSpotAngle = 36f;
            remoteSpotLight.intensity = 32f;
            remoteSpotLight.cullingMask = ~0;
            remoteSpotLight.shadows = LightShadows.None;

            // Luz cercana del haz de la linterna
            GameObject closeObj = new GameObject("RemotePlayer_FlashlightCloseFill");
            closeObj.transform.SetParent(remoteHeadLightPivot, false);
            closeObj.transform.localPosition = new Vector3(0f, -0.03f, 0.34f);
            remoteCloseFillLight = closeObj.AddComponent<Light>();
            remoteCloseFillLight.type = LightType.Point;
            remoteCloseFillLight.range = 9.5f;
            remoteCloseFillLight.intensity = 3.2f;
            remoteCloseFillLight.cullingMask = ~0;
            remoteCloseFillLight.shadows = LightShadows.None;

            // Luz de halo alrededor de la sombra para que siempre destaque su silueta en pasillos oscuros
            GameObject auraObj = new GameObject("RemotePlayer_TemporalAuraLight");
            auraObj.transform.SetParent(remotePresenceRoot.transform, false);
            auraObj.transform.localPosition = new Vector3(0f, 1.15f, 0f);
            remoteAuraLight = auraObj.AddComponent<Light>();
            remoteAuraLight.type = LightType.Point;
            remoteAuraLight.range = 4.8f;
            remoteAuraLight.intensity = 1.85f;
            remoteAuraLight.cullingMask = ~0;
            remoteAuraLight.shadows = LightShadows.None;

            // 5. Etiqueta flotante sutil sobre la cabeza de la sombra
            GameObject labelObj = new GameObject("ShadowFloatingLabel");
            labelObj.transform.SetParent(remotePresenceRoot.transform, false);
            labelObj.transform.localPosition = new Vector3(0f, 1.98f, 0f);
            floatingShadowLabel = labelObj.AddComponent<TextMesh>();
            floatingShadowLabel.fontSize = 36;
            floatingShadowLabel.characterSize = 0.026f;
            floatingShadowLabel.anchor = TextAnchor.LowerCenter;
            floatingShadowLabel.alignment = TextAlignment.Center;
            floatingShadowLabel.color = new Color(0.95f, 0.85f, 0.58f, 0.88f);
            floatingShadowLabel.text = "Sombra Temporal";
        }

        /// <summary>
        /// Construye la Sombra Temporal del Jugador Principal (Concept_Protagonista_A — Época 1929):
        /// - Moño trasero bajo recogido + gafas redondas finas.
        /// - Cuello alto de punto (turtleneck) + abrigo largo (trench coat) abierto hasta debajo de las rodillas con solapas.
        /// - Falda plisada midi bajo el abrigo + medias y zapatos Oxford.
        /// - Correa cruzada en diagonal + bolso cartero con dos hebillas en la cadera + cuaderno abierto en la mano izquierda.
        /// </summary>
        private void BuildProtagonistaAShadowRig()
        {
            shadowRigProtagonistaA = new GameObject("ShadowRig_Concept_Protagonista_A");
            shadowRigProtagonistaA.transform.SetParent(remotePresenceRoot.transform, false);

            // Pivote de Cabeza (Moño trasero + Gafas redondas)
            GameObject headPiv = new GameObject("HeadPivot_A");
            headPiv.transform.SetParent(shadowRigProtagonistaA.transform, false);
            headPiv.transform.localPosition = new Vector3(0f, 1.54f, 0f);
            headPivotA = headPiv.transform;

            // Cuello alto (Turtleneck)
            CreateSilhouettePart("Turtleneck_Collar", PrimitiveType.Cylinder, headPivotA,
                new Vector3(0f, -0.05f, 0f), new Vector3(0.135f, 0.065f, 0.135f), Quaternion.identity, shadowAccentMatA);

            // Cabeza y cabello recogido con moño trasero bajo (Low Back Bun de Concept_Protagonista_A)
            CreateSilhouettePart("Head_Skull", PrimitiveType.Sphere, headPivotA,
                new Vector3(0f, 0.11f, 0f), new Vector3(0.205f, 0.235f, 0.215f), Quaternion.identity, shadowCoreMatA);
            CreateSilhouettePart("HairCrown_Top", PrimitiveType.Sphere, headPivotA,
                new Vector3(0f, 0.14f, -0.01f), new Vector3(0.22f, 0.20f, 0.225f), Quaternion.identity, shadowCoreMatA);
            CreateSilhouettePart("HairBun_BackLow", PrimitiveType.Sphere, headPivotA,
                new Vector3(0f, 0.09f, -0.135f), new Vector3(0.115f, 0.115f, 0.105f), Quaternion.identity, shadowAccentMatA);
            CreateSilhouettePart("HairLocks_Left", PrimitiveType.Capsule, headPivotA,
                new Vector3(-0.095f, 0.08f, 0.04f), new Vector3(0.035f, 0.07f, 0.045f), Quaternion.Euler(12f, 0f, 8f), shadowCoreMatA);
            CreateSilhouettePart("HairLocks_Right", PrimitiveType.Capsule, headPivotA,
                new Vector3(0.095f, 0.08f, 0.04f), new Vector3(0.035f, 0.07f, 0.045f), Quaternion.Euler(12f, 0f, -8f), shadowCoreMatA);

            // Gafas redondas características de Concept_Protagonista_A
            CreateSilhouettePart("RoundGlass_Left", PrimitiveType.Cylinder, headPivotA,
                new Vector3(-0.044f, 0.11f, 0.108f), new Vector3(0.052f, 0.006f, 0.052f), Quaternion.Euler(90f, 0f, 0f), shadowAccentMatA);
            CreateSilhouettePart("RoundGlass_Right", PrimitiveType.Cylinder, headPivotA,
                new Vector3(0.044f, 0.11f, 0.108f), new Vector3(0.052f, 0.006f, 0.052f), Quaternion.Euler(90f, 0f, 0f), shadowAccentMatA);
            CreateSilhouettePart("RoundGlass_Bridge", PrimitiveType.Cube, headPivotA,
                new Vector3(0f, 0.115f, 0.11f), new Vector3(0.036f, 0.008f, 0.008f), Quaternion.identity, shadowAccentMatA);

            // Torso, Jersey de cuello alto y Abrigo Largo (Long Overcoat)
            CreateSilhouettePart("Sweater_InnerChest", PrimitiveType.Capsule, shadowRigProtagonistaA.transform,
                new Vector3(0f, 1.22f, 0.01f), new Vector3(0.28f, 0.26f, 0.20f), Quaternion.identity, shadowAccentMatA);
            CreateSilhouettePart("Coat_Shoulders", PrimitiveType.Cube, shadowRigProtagonistaA.transform,
                new Vector3(0f, 1.42f, -0.01f), new Vector3(0.44f, 0.09f, 0.24f), Quaternion.identity, shadowCoreMatA);
            CreateSilhouettePart("Coat_UpperBack", PrimitiveType.Cube, shadowRigProtagonistaA.transform,
                new Vector3(0f, 1.18f, -0.04f), new Vector3(0.38f, 0.44f, 0.18f), Quaternion.identity, shadowCoreMatA);

            // Solapas del abrigo largo (Coat Lapels)
            CreateSilhouettePart("CoatLapel_Left", PrimitiveType.Cube, shadowRigProtagonistaA.transform,
                new Vector3(-0.09f, 1.28f, 0.095f), new Vector3(0.08f, 0.26f, 0.03f), Quaternion.Euler(0f, 0f, -14f), shadowAccentMatA);
            CreateSilhouettePart("CoatLapel_Right", PrimitiveType.Cube, shadowRigProtagonistaA.transform,
                new Vector3(0.09f, 1.28f, 0.095f), new Vector3(0.08f, 0.26f, 0.03f), Quaternion.Euler(0f, 0f, 14f), shadowAccentMatA);

            // Faldones largos del abrigo (hasta debajo de la rodilla, Y = 0.42 a 1.02) + Falda plisada central
            CreateSilhouettePart("PleatedSkirt_Midi", PrimitiveType.Cylinder, shadowRigProtagonistaA.transform,
                new Vector3(0f, 0.72f, 0.01f), new Vector3(0.34f, 0.26f, 0.24f), Quaternion.identity, shadowAccentMatA);

            GameObject coatL = new GameObject("CoatLongPanel_LeftPivot");
            coatL.transform.SetParent(shadowRigProtagonistaA.transform, false);
            coatL.transform.localPosition = new Vector3(-0.14f, 0.98f, 0f);
            coatPanelLeftA = coatL.transform;
            CreateSilhouettePart("CoatLong_LeftWing", PrimitiveType.Cube, coatPanelLeftA,
                new Vector3(-0.02f, -0.28f, 0f), new Vector3(0.15f, 0.58f, 0.25f), Quaternion.Euler(0f, 0f, 4f), shadowCoreMatA);

            GameObject coatR = new GameObject("CoatLongPanel_RightPivot");
            coatR.transform.SetParent(shadowRigProtagonistaA.transform, false);
            coatR.transform.localPosition = new Vector3(0.14f, 0.98f, 0f);
            coatPanelRightA = coatR.transform;
            CreateSilhouettePart("CoatLong_RightWing", PrimitiveType.Cube, coatPanelRightA,
                new Vector3(0.02f, -0.28f, 0f), new Vector3(0.15f, 0.58f, 0.25f), Quaternion.Euler(0f, 0f, -4f), shadowCoreMatA);

            // Correa cruzada en diagonal y Bolso Cartero de Cuero con 2 hebillas (Messenger Satchel de Concept_Protagonista_A)
            CreateSilhouettePart("MessengerStrap_Front", PrimitiveType.Cube, shadowRigProtagonistaA.transform,
                new Vector3(0f, 1.18f, 0.115f), new Vector3(0.045f, 0.56f, 0.02f), Quaternion.Euler(0f, 0f, -34f), shadowAccentMatA);
            CreateSilhouettePart("MessengerStrap_Back", PrimitiveType.Cube, shadowRigProtagonistaA.transform,
                new Vector3(0f, 1.18f, -0.115f), new Vector3(0.045f, 0.56f, 0.02f), Quaternion.Euler(0f, 0f, 34f), shadowAccentMatA);
            CreateSilhouettePart("MessengerSatchel_Bag", PrimitiveType.Cube, shadowRigProtagonistaA.transform,
                new Vector3(-0.23f, 0.88f, -0.02f), new Vector3(0.11f, 0.22f, 0.28f), Quaternion.Euler(0f, 0f, 6f), shadowAccentMatA);
            CreateSilhouettePart("SatchelBuckle_1", PrimitiveType.Cube, shadowRigProtagonistaA.transform,
                new Vector3(-0.29f, 0.86f, 0.05f), new Vector3(0.015f, 0.08f, 0.025f), Quaternion.identity, shadowCoreMatA);
            CreateSilhouettePart("SatchelBuckle_2", PrimitiveType.Cube, shadowRigProtagonistaA.transform,
                new Vector3(-0.29f, 0.86f, -0.07f), new Vector3(0.015f, 0.08f, 0.025f), Quaternion.identity, shadowCoreMatA);

            // Brazo izquierdo doblado sosteniendo el Cuaderno/Diario Abierto (como en Concept_Protagonista_A)
            GameObject leftArmPiv = new GameObject("LeftArmNotebook_PivotA");
            leftArmPiv.transform.SetParent(shadowRigProtagonistaA.transform, false);
            leftArmPiv.transform.localPosition = new Vector3(-0.21f, 1.36f, 0f);
            leftArmNotebookPivotA = leftArmPiv.transform;

            CreateSilhouettePart("LeftUpperArm_A", PrimitiveType.Capsule, leftArmNotebookPivotA,
                new Vector3(-0.02f, -0.14f, 0.02f), new Vector3(0.095f, 0.16f, 0.095f), Quaternion.Euler(14f, 0f, 8f), shadowCoreMatA);
            CreateSilhouettePart("LeftForearm_A", PrimitiveType.Capsule, leftArmNotebookPivotA,
                new Vector3(0.04f, -0.24f, 0.14f), new Vector3(0.085f, 0.14f, 0.085f), Quaternion.Euler(72f, 24f, 0f), shadowCoreMatA);
            CreateSilhouettePart("OpenJournal_Notebook", PrimitiveType.Cube, leftArmNotebookPivotA,
                new Vector3(0.11f, -0.22f, 0.25f), new Vector3(0.16f, 0.12f, 0.03f), Quaternion.Euler(35f, 12f, -8f), shadowAccentMatA);

            // Piernas articuladas con medias y Zapatos Oxford
            GameObject legLPiv = new GameObject("LegLeft_PivotA");
            legLPiv.transform.SetParent(shadowRigProtagonistaA.transform, false);
            legLPiv.transform.localPosition = new Vector3(-0.095f, 0.62f, 0f);
            legLeftPivotA = legLPiv.transform;
            CreateSilhouettePart("LegLeft_StockingA", PrimitiveType.Capsule, legLeftPivotA,
                new Vector3(0f, -0.28f, 0f), new Vector3(0.095f, 0.26f, 0.095f), Quaternion.identity, shadowCoreMatA);
            CreateSilhouettePart("OxfordShoe_LeftA", PrimitiveType.Cube, legLeftPivotA,
                new Vector3(0f, -0.56f, 0.045f), new Vector3(0.095f, 0.075f, 0.21f), Quaternion.identity, shadowAccentMatA);

            GameObject legRPiv = new GameObject("LegRight_PivotA");
            legRPiv.transform.SetParent(shadowRigProtagonistaA.transform, false);
            legRPiv.transform.localPosition = new Vector3(0.095f, 0.62f, 0f);
            legRightPivotA = legRPiv.transform;
            CreateSilhouettePart("LegRight_StockingA", PrimitiveType.Capsule, legRightPivotA,
                new Vector3(0f, -0.28f, 0f), new Vector3(0.095f, 0.26f, 0.095f), Quaternion.identity, shadowCoreMatA);
            CreateSilhouettePart("OxfordShoe_RightA", PrimitiveType.Cube, legRightPivotA,
                new Vector3(0f, -0.56f, 0.045f), new Vector3(0.095f, 0.075f, 0.21f), Quaternion.identity, shadowAccentMatA);
        }

        /// <summary>
        /// Construye la Sombra Temporal del Segundo Jugador (Concept_Protagonista_B — Época Ruinas):
        /// - Boina clásica inclinada (beret) sobre melena corta ondulada (wavy bob hair).
        /// - Bufanda gruesa tejida al cuello con caída vertical sobre el pecho izquierdo y flecos + lazo fino.
        /// - Chaqueta sastre corta (short blazer) + correas cruzadas en X con estuche óptico derecho y bolso izquierdo.
        /// - Pantalones de vestir rectos hasta el tobillo + botines altos acordonados.
        /// </summary>
        private void BuildProtagonistaBShadowRig()
        {
            shadowRigProtagonistaB = new GameObject("ShadowRig_Concept_Protagonista_B");
            shadowRigProtagonistaB.transform.SetParent(remotePresenceRoot.transform, false);

            // Pivote de Cabeza (Boina inclinada + Melena corta ondulada)
            GameObject headPiv = new GameObject("HeadPivot_B");
            headPiv.transform.SetParent(shadowRigProtagonistaB.transform, false);
            headPiv.transform.localPosition = new Vector3(0f, 1.54f, 0f);
            headPivotB = headPiv.transform;

            CreateSilhouettePart("Head_SkullB", PrimitiveType.Sphere, headPivotB,
                new Vector3(0f, 0.11f, 0f), new Vector3(0.205f, 0.23f, 0.21f), Quaternion.identity, shadowCoreMatB);

            // Melena corta ondulada a ambos lados (Wavy Bob Hair de Concept_Protagonista_B)
            CreateSilhouettePart("WavyBob_Left", PrimitiveType.Capsule, headPivotB,
                new Vector3(-0.105f, 0.075f, 0.0f), new Vector3(0.065f, 0.095f, 0.14f), Quaternion.Euler(0f, 0f, -10f), shadowCoreMatB);
            CreateSilhouettePart("WavyBob_Right", PrimitiveType.Capsule, headPivotB,
                new Vector3(0.105f, 0.075f, 0.0f), new Vector3(0.065f, 0.095f, 0.14f), Quaternion.Euler(0f, 0f, 10f), shadowCoreMatB);
            CreateSilhouettePart("WavyBob_Back", PrimitiveType.Cube, headPivotB,
                new Vector3(0f, 0.075f, -0.095f), new Vector3(0.21f, 0.15f, 0.06f), Quaternion.identity, shadowCoreMatB);

            // Boina oscura inclinada (Tilted Beret de Concept_Protagonista_B)
            CreateSilhouettePart("TiltedBeret_Crown", PrimitiveType.Cylinder, headPivotB,
                new Vector3(0.015f, 0.215f, -0.01f), new Vector3(0.265f, 0.038f, 0.255f), Quaternion.Euler(-6f, 0f, -11f), shadowAccentMatB);
            CreateSilhouettePart("TiltedBeret_Band", PrimitiveType.Cylinder, headPivotB,
                new Vector3(0f, 0.185f, 0f), new Vector3(0.215f, 0.022f, 0.215f), Quaternion.identity, shadowCoreMatB);

            // Bufanda gruesa tejida al cuello + caída frontal con flecos (Knitted Scarf de Concept_Protagonista_B)
            CreateSilhouettePart("Scarf_NeckRing", PrimitiveType.Cylinder, shadowRigProtagonistaB.transform,
                new Vector3(0f, 1.47f, 0.01f), new Vector3(0.23f, 0.065f, 0.22f), Quaternion.identity, shadowAccentMatB);

            GameObject scarfPiv = new GameObject("ScarfFrontTail_PivotB");
            scarfPiv.transform.SetParent(shadowRigProtagonistaB.transform, false);
            scarfPiv.transform.localPosition = new Vector3(0.075f, 1.43f, 0.115f);
            scarfTailPivotB = scarfPiv.transform;
            CreateSilhouettePart("Scarf_VerticalDrape", PrimitiveType.Cube, scarfTailPivotB,
                new Vector3(0f, -0.18f, 0f), new Vector3(0.085f, 0.34f, 0.028f), Quaternion.Euler(0f, 0f, 3f), shadowAccentMatB);
            CreateSilhouettePart("Scarf_BottomFringe", PrimitiveType.Cube, scarfTailPivotB,
                new Vector3(0f, -0.37f, 0f), new Vector3(0.092f, 0.045f, 0.022f), Quaternion.identity, shadowCoreMatB);

            // Chaqueta sastre corta entallada (Short Tailored Blazer hasta la cadera alta)
            CreateSilhouettePart("Blazer_Torso", PrimitiveType.Cube, shadowRigProtagonistaB.transform,
                new Vector3(0f, 1.18f, 0f), new Vector3(0.35f, 0.44f, 0.21f), Quaternion.identity, shadowCoreMatB);
            CreateSilhouettePart("Blazer_Shoulders", PrimitiveType.Cube, shadowRigProtagonistaB.transform,
                new Vector3(0f, 1.40f, 0f), new Vector3(0.43f, 0.08f, 0.23f), Quaternion.identity, shadowCoreMatB);
            CreateSilhouettePart("Shirt_InnerV", PrimitiveType.Cube, shadowRigProtagonistaB.transform,
                new Vector3(0f, 1.28f, 0.108f), new Vector3(0.11f, 0.22f, 0.015f), Quaternion.identity, shadowAccentMatB);

            // Correas cruzadas en X y los dos estuches en las caderas (Cámara/Óptica derecha + Estuche izquierdo)
            CreateSilhouettePart("CrossStrap_X1", PrimitiveType.Cube, shadowRigProtagonistaB.transform,
                new Vector3(0f, 1.18f, 0.112f), new Vector3(0.035f, 0.52f, 0.018f), Quaternion.Euler(0f, 0f, 32f), shadowAccentMatB);
            CreateSilhouettePart("CrossStrap_X2", PrimitiveType.Cube, shadowRigProtagonistaB.transform,
                new Vector3(0f, 1.18f, 0.112f), new Vector3(0.035f, 0.52f, 0.018f), Quaternion.Euler(0f, 0f, -32f), shadowAccentMatB);

            // Estuche óptico/cámara en cadera derecha + lente cilíndrica (tal cual Concept_Protagonista_B)
            CreateSilhouettePart("HipOpticalCase_Right", PrimitiveType.Cube, shadowRigProtagonistaB.transform,
                new Vector3(0.19f, 0.96f, 0.09f), new Vector3(0.13f, 0.11f, 0.10f), Quaternion.Euler(0f, 14f, 0f), shadowAccentMatB);
            CreateSilhouettePart("HipOpticalLens_Right", PrimitiveType.Cylinder, shadowRigProtagonistaB.transform,
                new Vector3(0.20f, 0.96f, 0.155f), new Vector3(0.065f, 0.035f, 0.065f), Quaternion.Euler(90f, 14f, 0f), shadowCoreMatB);

            // Estuche rectangular vertical en cadera izquierda (tal cual Concept_Protagonista_B)
            CreateSilhouettePart("HipRecorderPouch_Left", PrimitiveType.Cube, shadowRigProtagonistaB.transform,
                new Vector3(-0.20f, 0.94f, 0.04f), new Vector3(0.09f, 0.17f, 0.12f), Quaternion.Euler(0f, -10f, 4f), shadowAccentMatB);

            // Brazo izquierdo con mitón (Fingerless Glove)
            GameObject leftArmPiv = new GameObject("LeftArm_PivotB");
            leftArmPiv.transform.SetParent(shadowRigProtagonistaB.transform, false);
            leftArmPiv.transform.localPosition = new Vector3(-0.21f, 1.36f, 0f);
            leftArmPivotB = leftArmPiv.transform;
            CreateSilhouettePart("LeftArm_SleeveB", PrimitiveType.Capsule, leftArmPivotB,
                new Vector3(-0.02f, -0.22f, 0f), new Vector3(0.095f, 0.24f, 0.095f), Quaternion.Euler(0f, 0f, 5f), shadowCoreMatB);
            CreateSilhouettePart("LeftHand_MittenB", PrimitiveType.Sphere, leftArmPivotB,
                new Vector3(-0.04f, -0.46f, 0.01f), new Vector3(0.075f, 0.095f, 0.075f), Quaternion.identity, shadowAccentMatB);

            // Pantalones rectos de vestir y Botines acordonados (Tailored Trousers & Lace-Up Boots)
            GameObject legLPiv = new GameObject("LegLeft_PivotB");
            legLPiv.transform.SetParent(shadowRigProtagonistaB.transform, false);
            legLPiv.transform.localPosition = new Vector3(-0.095f, 0.92f, 0f);
            legLeftPivotB = legLPiv.transform;
            CreateSilhouettePart("TrouserLeg_LeftB", PrimitiveType.Cylinder, legLeftPivotB,
                new Vector3(0f, -0.36f, 0f), new Vector3(0.125f, 0.36f, 0.125f), Quaternion.identity, shadowCoreMatB);
            CreateSilhouettePart("AnkleBoot_LeftB", PrimitiveType.Cube, legLeftPivotB,
                new Vector3(0f, -0.82f, 0.045f), new Vector3(0.105f, 0.12f, 0.22f), Quaternion.identity, shadowAccentMatB);

            GameObject legRPiv = new GameObject("LegRight_PivotB");
            legRPiv.transform.SetParent(shadowRigProtagonistaB.transform, false);
            legRPiv.transform.localPosition = new Vector3(0.095f, 0.92f, 0f);
            legRightPivotB = legRPiv.transform;
            CreateSilhouettePart("TrouserLeg_RightB", PrimitiveType.Cylinder, legRPiv.transform,
                new Vector3(0f, -0.36f, 0f), new Vector3(0.125f, 0.36f, 0.125f), Quaternion.identity, shadowCoreMatB);
            CreateSilhouettePart("AnkleBoot_RightB", PrimitiveType.Cube, legRPiv.transform,
                new Vector3(0f, -0.82f, 0.045f), new Vector3(0.105f, 0.12f, 0.22f), Quaternion.identity, shadowAccentMatB);
        }

        private static Material CreateShadowMaterial(Shader shader, Color baseDarkColor, Color rimEmissionColor, float smoothness)
        {
            Material mat = new Material(shader);
            mat.color = baseDarkColor;
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", baseDarkColor);
            if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", smoothness);
            if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", 0.15f);
            mat.EnableKeyword("_EMISSION");
            if (mat.HasProperty("_EmissionColor"))
            {
                mat.SetColor("_EmissionColor", rimEmissionColor);
            }
            return mat;
        }

        private static GameObject CreateSilhouettePart(
            string name,
            PrimitiveType type,
            Transform parent,
            Vector3 localPos,
            Vector3 localScale,
            Quaternion localRot,
            Material materialToAssign = null)
        {
            GameObject part = GameObject.CreatePrimitive(type);
            part.name = name;
            part.layer = 0;
            part.transform.SetParent(parent, false);
            part.transform.localPosition = localPos;
            part.transform.localRotation = localRot;
            part.transform.localScale = localScale;

            Collider col = part.GetComponent<Collider>();
            if (col != null)
            {
                Destroy(col);
            }
            if (materialToAssign != null)
            {
                Renderer r = part.GetComponent<Renderer>();
                if (r != null) r.sharedMaterial = materialToAssign;
            }
            return part;
        }

        private void ApplyRemoteEraStyling()
        {
            EnsureRemotePresenceBuilt();

            // Jugador Principal (Época 1929) -> Sombra de Concept_Protagonista_A
            // Segundo Jugador (Época Ruinas) -> Sombra de Concept_Protagonista_B
            bool isProtagonistA_1929 = assignedEra == EraVisual.Glory1929;

            if (shadowRigProtagonistaA != null)
            {
                shadowRigProtagonistaA.SetActive(isProtagonistA_1929);
            }
            if (shadowRigProtagonistaB != null)
            {
                shadowRigProtagonistaB.SetActive(!isProtagonistA_1929);
            }

            if (floorRippleRingTransform != null)
            {
                Renderer rr = floorRippleRingTransform.GetComponent<Renderer>();
                if (rr != null)
                {
                    rr.sharedMaterial = isProtagonistA_1929 ? shadowAccentMatA : shadowAccentMatB;
                }
            }

            if (floatingShadowLabel != null)
            {
                string roleTag = isProtagonistA_1929
                    ? "1929 · Protagonista A"
                    : "Ruinas · Protagonista B";
                floatingShadowLabel.text = $"{syncedDisplayName}\n<size=24>({roleTag})</size>";
                floatingShadowLabel.color = isProtagonistA_1929
                    ? new Color(0.96f, 0.82f, 0.48f, 0.90f)
                    : new Color(0.68f, 0.86f, 1.0f, 0.90f);
            }

            if (remoteAuraLight != null)
            {
                remoteAuraLight.color = isProtagonistA_1929
                    ? new Color(0.96f, 0.78f, 0.42f)
                    : new Color(0.52f, 0.76f, 0.98f);
            }

            if (remoteSpotLight != null)
            {
                remoteSpotLight.color = isProtagonistA_1929
                    ? new Color(1.0f, 0.92f, 0.76f)
                    : new Color(0.88f, 0.94f, 1.0f);
            }

            if (remoteCloseFillLight != null && remoteSpotLight != null)
            {
                remoteCloseFillLight.color = remoteSpotLight.color;
            }
        }

        private void ApplyRemoteFlashlightState()
        {
            if (remoteSpotLight != null)
            {
                remoteSpotLight.enabled = flashlightActive;
            }
            if (remoteCloseFillLight != null)
            {
                remoteCloseFillLight.enabled = flashlightActive;
            }
        }

        /// <summary>
        /// Actualización manual para el compañero simulado con [F2] en pruebas de un solo equipo.
        /// </summary>
        public void SetSimulatedFlashlightAndPitch(bool isLit, float pitch)
        {
            flashlightActive = isLit;
            syncedCameraPitch = pitch;
            ApplyRemoteFlashlightState();
        }
    }
}
