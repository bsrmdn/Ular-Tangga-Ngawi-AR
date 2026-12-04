using System;
using System.Collections;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace ARNgawi.Gameplay
{
    /// <summary>
    /// Pemetaan arah lokal sisi kubus dadu ke nilai angka (1-6).
    /// Pasangan sisi berlawanan standar berjumlah 7 (1-6, 2-5, 3-4).
    /// </summary>
    [Serializable]
    public struct DiceFaceMapping
    {
        public Vector3 localDirection;

        [Range(1, 6)]
        public int faceValue;

        public DiceFaceMapping(Vector3 localDirection, int faceValue)
        {
            this.localDirection = localDirection;
            this.faceValue = Mathf.Clamp(faceValue, 1, 6);
        }
    }

    /// <summary>
    /// Stage fisika dadu 3D tertutup yang terisolasi dari area AR (misal di (0, -100, 0)),
    /// direkam kamera sekunder URP ke RenderTexture untuk ditampilkan di RawImage UI.
    /// </summary>
    public class DicePhysicsStage : MonoBehaviour
    {
        [Header("Referensi Stage & Kamera")]
        [SerializeField]
        private Rigidbody diceRigidbody;

        [SerializeField]
        private Collider diceCollider;

        [SerializeField]
        private Camera diceCamera;

        [SerializeField]
        private RenderTexture targetRenderTexture;

        [Tooltip("Material fisika pantulan rendah. Jika kosong, dibuat otomatis saat Awake.")]
        [SerializeField]
        private PhysicsMaterial lowBouncePhysicsMaterial;

        [Header("Isolasi Layer & Kotak Tertutup")]
        [SerializeField]
        private string diceLayerName = "DiceStage";

        [SerializeField]
        private Vector3 stageWorldPosition = new Vector3(0f, -100f, 0f);

        [SerializeField]
        private bool moveToStagePositionOnAwake;

        [SerializeField]
        private Vector3 enclosureSize = new Vector3(0.74f, 0.75f, 0.74f);

        [Min(0.02f)]
        [SerializeField]
        private float wallThickness = 0.1f;

        [SerializeField]
        private bool ensureEnclosureCollidersOnAwake = true;

        [Header("Parameter Lemparan & Deteksi Diam")]
        [Min(0.05f)]
        [SerializeField]
        private float dropHeightOffset = 0.35f;

        [Min(0f)]
        [SerializeField]
        private float randomHorizontalOffset = 0.12f;

        [Min(0.5f)]
        [SerializeField]
        private float minUpwardImpulse = 2.5f;

        [Min(0.5f)]
        [SerializeField]
        private float maxUpwardImpulse = 4.2f;

        [Min(0f)]
        [SerializeField]
        private float maxLateralImpulse = 1.2f;

        [Min(0.5f)]
        [SerializeField]
        private float minTorqueImpulse = 3.0f;

        [Min(0.5f)]
        [SerializeField]
        private float maxTorqueImpulse = 6.5f;

        [Min(0.1f)]
        [SerializeField]
        private float minRollDuration = 0.45f;

        [Tooltip("Durasi dadu harus diam sebelum membaca sisi atas.")]
        [Min(0.1f)]
        [SerializeField]
        private float settleRequiredSeconds = 0.5f;

        [Min(0.005f)]
        [SerializeField]
        private float linearVelocityThreshold = 0.03f;

        [Min(0.005f)]
        [SerializeField]
        private float angularVelocityThreshold = 0.08f;

        [Tooltip("Minimum dot product terhadap Vector3.up agar sisi dadu dianggap rata (tidak miring/menyangkut).")]
        [Range(0.5f, 0.99f)]
        [SerializeField]
        private float minTopFaceDot = 0.85f;

        [Min(1f)]
        [SerializeField]
        private float rollTimeoutSeconds = 4.0f;

        [Min(1)]
        [SerializeField]
        private int maxAutoRerolls = 5;

        [Header("Pemetaan 6 Sisi Dadu (Lokal -> Nilai 1-6)")]
        [SerializeField]
        private DiceFaceMapping[] faceMappings =
        {
            new DiceFaceMapping(Vector3.up, 1),
            new DiceFaceMapping(Vector3.down, 6),
            new DiceFaceMapping(Vector3.forward, 2),
            new DiceFaceMapping(Vector3.back, 5),
            new DiceFaceMapping(Vector3.right, 3),
            new DiceFaceMapping(Vector3.left, 4)
        };

        private Coroutine rollRoutine;
        private PhysicsMaterial runtimePhysicsMaterial;

        public bool IsRolling { get; private set; }
        public int LastResult { get; private set; }
        public Camera DiceCamera => diceCamera;
        public RenderTexture TargetRenderTexture =>
            targetRenderTexture != null
                ? targetRenderTexture
                : (diceCamera != null ? diceCamera.targetTexture : null);

        /// <summary>
        /// Dipicu setiap kali lemparan dadu 3D dimulai.
        /// </summary>
        public event Action OnDiceRollStarted;

        /// <summary>
        /// Dipicu saat dadu selesai bergulir dan sisi atas valid (1-6) terbaca.
        /// </summary>
        public event Action<int> OnDiceRollCompleted;

        private void Awake()
        {
            if (moveToStagePositionOnAwake)
            {
                transform.position = stageWorldPosition;
            }

            if (faceMappings == null || faceMappings.Length != 6)
            {
                ResetStandardFaceMappings();
            }

            EnsurePhysicsMaterial();
            ConfigureDiceRigidbody();
            ConfigureCameraAndLayer();

            if (ensureEnclosureCollidersOnAwake && transform.Find("Enclosure") == null)
            {
                EnsureEnclosureColliders();
            }
        }

        private void OnDestroy()
        {
            if (runtimePhysicsMaterial != null)
            {
                Destroy(runtimePhysicsMaterial);
                runtimePhysicsMaterial = null;
            }
        }

        /// <summary>
        /// Memulai lemparan dadu fisika 3D dengan impuls & torsi acak serta deteksi auto re-roll.
        /// </summary>
        public void RollDice()
        {
            if (IsRolling)
            {
                return;
            }

            if (diceRigidbody == null)
            {
                Debug.LogWarning("[DicePhysicsStage] diceRigidbody belum terpasang. Fallback ke angka acak.", this);
                OnDiceRollStarted?.Invoke();
                LastResult = UnityEngine.Random.Range(1, 7);
                OnDiceRollCompleted?.Invoke(LastResult);
                return;
            }

            if (rollRoutine != null)
            {
                StopCoroutine(rollRoutine);
            }

            IsRolling = true;
            OnDiceRollStarted?.Invoke();
            rollRoutine = StartCoroutine(RollAndSettleRoutine());
        }

        /// <summary>
        /// Membatalkan animasi/simulasi lemparan yang sedang berjalan.
        /// </summary>
        public void CancelRoll()
        {
            if (rollRoutine != null)
            {
                StopCoroutine(rollRoutine);
                rollRoutine = null;
            }

            IsRolling = false;
        }

        /// <summary>
        /// Membaca sisi dadu yang paling menghadap ke Vector3.up saat ini beserta nilai dot product-nya.
        /// </summary>
        public int EvaluateTopFace(out float bestDot)
        {
            bestDot = -1f;
            int bestFace = 1;

            if (diceRigidbody == null || faceMappings == null || faceMappings.Length == 0)
            {
                return bestFace;
            }

            Transform diceTransform = diceRigidbody.transform;
            for (int i = 0; i < faceMappings.Length; i++)
            {
                Vector3 localDir = faceMappings[i].localDirection;
                if (localDir.sqrMagnitude < 0.0001f)
                {
                    continue;
                }

                Vector3 worldDir = diceTransform.TransformDirection(localDir.normalized);
                float dot = Vector3.Dot(worldDir, Vector3.up);
                if (dot > bestDot)
                {
                    bestDot = dot;
                    bestFace = Mathf.Clamp(faceMappings[i].faceValue, 1, 6);
                }
            }

            return bestFace;
        }

        /// <summary>
        /// Memvalidasi bahwa pemetaan sisi berisi tepat angka 1 sampai 6 tanpa duplikasi.
        /// </summary>
        public bool ValidateFaceMappings()
        {
            if (faceMappings == null || faceMappings.Length != 6)
            {
                Debug.LogWarning("[DicePhysicsStage] faceMappings harus berisi tepat 6 entri.", this);
                return false;
            }

            bool[] seen = new bool[7];
            for (int i = 0; i < faceMappings.Length; i++)
            {
                int val = faceMappings[i].faceValue;
                if (val < 1 || val > 6 || seen[val])
                {
                    Debug.LogWarning($"[DicePhysicsStage] Pemetaan sisi dadu tidak valid pada indeks {i} (nilai {val}).", this);
                    return false;
                }

                seen[val] = true;
            }

            return true;
        }

        /// <summary>
        /// Mengembalikan pemetaan 6 sisi ke standar dadu (sisi berlawanan berjumlah 7).
        /// </summary>
        [ContextMenu("Reset Pemetaan Sisi Dadu Standar (Berlawanan = 7)")]
        public void ResetStandardFaceMappings()
        {
            faceMappings = new[]
            {
                new DiceFaceMapping(Vector3.up, 1),
                new DiceFaceMapping(Vector3.down, 6),
                new DiceFaceMapping(Vector3.forward, 2),
                new DiceFaceMapping(Vector3.back, 5),
                new DiceFaceMapping(Vector3.right, 3),
                new DiceFaceMapping(Vector3.left, 4)
            };
        }

        /// <summary>
        /// Membangun kotak pembatas tertutup (lantai + 4 dinding + atap transparan) agar dadu tidak keluar frame.
        /// </summary>
        [ContextMenu("Bangun Kotak Pembatas Tertutup")]
        public void EnsureEnclosureColliders()
        {
            EnsurePhysicsMaterial();

            Transform existing = transform.Find("Enclosure");
            if (existing != null)
            {
                if (Application.isPlaying)
                {
                    Destroy(existing.gameObject);
                }
                else
                {
                    DestroyImmediate(existing.gameObject);
                }
            }

            GameObject enclosureRoot = new GameObject("Enclosure");
            enclosureRoot.transform.SetParent(transform, false);
            ApplyDiceLayerRecursive(enclosureRoot);

            Vector3 half = enclosureSize * 0.5f;
            float t = Mathf.Max(0.02f, wallThickness);
            float halfT = t * 0.5f;

            // Lantai
            CreateWallCollider(
                enclosureRoot.transform,
                "Floor",
                new Vector3(0f, -halfT, 0f),
                new Vector3(enclosureSize.x + t * 2f, t, enclosureSize.z + t * 2f));

            // Atap (transparan / tanpa MeshRenderer agar kamera di atas tetap bisa merekam)
            CreateWallCollider(
                enclosureRoot.transform,
                "Ceiling",
                new Vector3(0f, enclosureSize.y + halfT, 0f),
                new Vector3(enclosureSize.x + t * 2f, t, enclosureSize.z + t * 2f));

            // 4 Dinding pembatas
            CreateWallCollider(
                enclosureRoot.transform,
                "Wall_North",
                new Vector3(0f, half.y, half.z + halfT),
                new Vector3(enclosureSize.x + t * 2f, enclosureSize.y, t));

            CreateWallCollider(
                enclosureRoot.transform,
                "Wall_South",
                new Vector3(0f, half.y, -half.z - halfT),
                new Vector3(enclosureSize.x + t * 2f, enclosureSize.y, t));

            CreateWallCollider(
                enclosureRoot.transform,
                "Wall_East",
                new Vector3(half.x + halfT, half.y, 0f),
                new Vector3(t, enclosureSize.y, enclosureSize.z));

            CreateWallCollider(
                enclosureRoot.transform,
                "Wall_West",
                new Vector3(-half.x - halfT, half.y, 0f),
                new Vector3(t, enclosureSize.y, enclosureSize.z));
        }

        private IEnumerator RollAndSettleRoutine()
        {
            int attempts = 0;
            int resolvedFace = 1;

            while (attempts <= maxAutoRerolls)
            {
                attempts++;
                ApplyThrowImpulse();

                float elapsed = 0f;
                float stillTimer = 0f;
                bool settledValid = false;

                float linSqThreshold = linearVelocityThreshold * linearVelocityThreshold;
                float angSqThreshold = angularVelocityThreshold * angularVelocityThreshold;

                while (elapsed < rollTimeoutSeconds)
                {
                    yield return new WaitForFixedUpdate();
                    elapsed += Time.fixedDeltaTime;

                    if (elapsed < minRollDuration)
                    {
                        continue;
                    }

                    bool isStill =
                        diceRigidbody.linearVelocity.sqrMagnitude <= linSqThreshold &&
                        diceRigidbody.angularVelocity.sqrMagnitude <= angSqThreshold;

                    if (isStill)
                    {
                        stillTimer += Time.fixedDeltaTime;
                        if (stillTimer >= settleRequiredSeconds)
                        {
                            resolvedFace = EvaluateTopFace(out float bestDot);
                            if (bestDot >= minTopFaceDot)
                            {
                                settledValid = true;
                                break;
                            }

                            // Dadu miring atau menyangkut di sudut -> lempar ulang otomatis
                            Debug.Log($"[DicePhysicsStage] Dadu miring (dot={bestDot:F2} < {minTopFaceDot:F2}), lempar ulang otomatis (#{attempts}).");
                            break;
                        }
                    }
                    else
                    {
                        stillTimer = 0f;
                    }
                }

                if (settledValid)
                {
                    break;
                }

                if (attempts > maxAutoRerolls)
                {
                    resolvedFace = EvaluateTopFace(out float fallbackDot);
                    if (fallbackDot < 0.5f)
                    {
                        resolvedFace = UnityEngine.Random.Range(1, 7);
                    }

                    Debug.LogWarning($"[DicePhysicsStage] Mencapai batas auto re-roll ({maxAutoRerolls}). Menggunakan hasil fallback: {resolvedFace}.");
                    break;
                }

                if (elapsed >= rollTimeoutSeconds)
                {
                    Debug.Log($"[DicePhysicsStage] Timeout simulasi dadu ({rollTimeoutSeconds:F1}s), lempar ulang otomatis (#{attempts}).");
                }
            }

            LastResult = Mathf.Clamp(resolvedFace, 1, 6);
            IsRolling = false;
            rollRoutine = null;
            OnDiceRollCompleted?.Invoke(LastResult);
        }

        private void ApplyThrowImpulse()
        {
            Vector3 localSpawn = new Vector3(
                UnityEngine.Random.Range(-randomHorizontalOffset, randomHorizontalOffset),
                Mathf.Clamp(dropHeightOffset, 0.1f, Mathf.Max(0.15f, enclosureSize.y - 0.15f)),
                UnityEngine.Random.Range(-randomHorizontalOffset, randomHorizontalOffset));

            diceRigidbody.linearVelocity = Vector3.zero;
            diceRigidbody.angularVelocity = Vector3.zero;
            diceRigidbody.transform.localPosition = localSpawn;
            diceRigidbody.transform.localRotation = UnityEngine.Random.rotationUniform;

            float upImpulse = UnityEngine.Random.Range(minUpwardImpulse, Mathf.Max(minUpwardImpulse, maxUpwardImpulse));
            Vector3 force = new Vector3(
                UnityEngine.Random.Range(-maxLateralImpulse, maxLateralImpulse),
                upImpulse,
                UnityEngine.Random.Range(-maxLateralImpulse, maxLateralImpulse));

            Vector3 torque = UnityEngine.Random.onUnitSphere *
                             UnityEngine.Random.Range(minTorqueImpulse, Mathf.Max(minTorqueImpulse, maxTorqueImpulse));

            diceRigidbody.WakeUp();
            diceRigidbody.AddForce(force, ForceMode.Impulse);
            diceRigidbody.AddTorque(torque, ForceMode.Impulse);
        }

        private void ConfigureDiceRigidbody()
        {
            if (diceRigidbody == null)
            {
                diceRigidbody = GetComponentInChildren<Rigidbody>();
            }

            if (diceRigidbody == null)
            {
                return;
            }

            diceRigidbody.collisionDetectionMode = CollisionDetectionMode.Continuous;
            diceRigidbody.interpolation = RigidbodyInterpolation.Interpolate;
            diceRigidbody.linearDamping = 0.2f;
            diceRigidbody.angularDamping = 0.35f;

            if (diceCollider == null)
            {
                diceCollider = diceRigidbody.GetComponent<Collider>();
            }

            if (diceCollider != null && lowBouncePhysicsMaterial != null)
            {
                diceCollider.sharedMaterial = lowBouncePhysicsMaterial;
            }
        }

        private void ConfigureCameraAndLayer()
        {
            if (diceCamera == null)
            {
                diceCamera = GetComponentInChildren<Camera>();
            }

            if (diceCamera != null)
            {
                if (targetRenderTexture == null && diceCamera.targetTexture == null)
                {
                    targetRenderTexture = new RenderTexture(512, 512, 24, RenderTextureFormat.ARGB32)
                    {
                        name = "Runtime_DiceRenderTexture",
                        antiAliasing = 1,
                        useMipMap = false,
                        autoGenerateMips = false
                    };
                    targetRenderTexture.Create();
                }

                if (targetRenderTexture != null)
                {
                    if (!targetRenderTexture.IsCreated())
                    {
                        targetRenderTexture.Create();
                    }

                    diceCamera.targetTexture = targetRenderTexture;
                }

                diceCamera.clearFlags = CameraClearFlags.SolidColor;
                diceCamera.allowMSAA = false;
                diceCamera.allowHDR = false;
                diceCamera.depth = -1f;

                if (diceCamera.TryGetComponent(out AudioListener listener))
                {
                    listener.enabled = false;
                }

                if (diceCamera.TryGetComponent(out UniversalAdditionalCameraData urpCam))
                {
                    urpCam.renderType = CameraRenderType.Base;
                    // Wajib false di ARCore/Android agar kamera RenderTexture tidak masuk jalur XR rendering.
                    urpCam.allowXRRendering = false;
                    urpCam.allowHDROutput = false;
                }

                int layer = LayerMask.NameToLayer(diceLayerName);
                if (layer >= 0)
                {
                    diceCamera.cullingMask = 1 << layer;
                }
            }

            ApplyDiceLayerRecursive(gameObject);
        }

        private void EnsurePhysicsMaterial()
        {
            if (lowBouncePhysicsMaterial != null)
            {
                return;
            }

            runtimePhysicsMaterial = new PhysicsMaterial("Runtime_DiceLowBounce")
            {
                bounciness = 0.25f,
                dynamicFriction = 0.5f,
                staticFriction = 0.55f,
                bounceCombine = PhysicsMaterialCombine.Minimum,
                frictionCombine = PhysicsMaterialCombine.Average
            };
            lowBouncePhysicsMaterial = runtimePhysicsMaterial;
        }

        private void CreateWallCollider(Transform parent, string wallName, Vector3 localCenter, Vector3 size)
        {
            GameObject wall = new GameObject(wallName);
            wall.transform.SetParent(parent, false);
            wall.transform.localPosition = localCenter;
            ApplyDiceLayerRecursive(wall);

            BoxCollider box = wall.AddComponent<BoxCollider>();
            box.size = size;
            if (lowBouncePhysicsMaterial != null)
            {
                box.sharedMaterial = lowBouncePhysicsMaterial;
            }
        }

        private void ApplyDiceLayerRecursive(GameObject target)
        {
            int layer = LayerMask.NameToLayer(diceLayerName);
            if (layer < 0 || target == null)
            {
                return;
            }

            target.layer = layer;
            foreach (Transform child in target.transform)
            {
                ApplyDiceLayerRecursive(child.gameObject);
            }
        }

        [ContextMenu("Test: Lempar Dadu 3D")]
        private void EditorTestRollDice()
        {
            if (!Application.isPlaying)
            {
                Debug.LogWarning("[DicePhysicsStage] Masuk ke Play Mode terlebih dahulu untuk menguji lemparan dadu.");
                return;
            }

            RollDice();
        }
    }
}
