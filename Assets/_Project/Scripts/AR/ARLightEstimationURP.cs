using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.XR.ARFoundation;

namespace ARNgawi.AR
{
    /// <summary>
    /// Menyelaraskan Directional Light URP (intensitas, warna/temperatur, arah bayangan)
    /// dengan data ARCore Light Estimation melalui ARCameraManager.frameReceived,
    /// dengan fallback aman saat berjalan di XR Simulation atau perangkat tanpa data lengkap.
    /// </summary>
    public class ARLightEstimationURP : MonoBehaviour
    {
        [Header("Referensi")]
        [SerializeField]
        private ARCameraManager cameraManager;

        [SerializeField]
        private Light targetLight;

        [Header("Konfigurasi Estimasi Cahaya URP")]
        [Tooltip("Otomatis meminta fitur Light Estimation pada ARCameraManager saat aktif.")]
        [SerializeField]
        private bool autoConfigureCameraLightEstimation = true;

        [Min(0.5f)]
        [SerializeField]
        private float smoothingSpeed = 6f;

        [Header("Intensitas")]
        [Min(0.1f)]
        [SerializeField]
        private float intensityMultiplier = 1f;

        [Min(0f)]
        [SerializeField]
        private float minIntensity = 0.25f;

        [Min(0.25f)]
        [SerializeField]
        private float maxIntensity = 2.2f;

        [Header("Warna & Arah Cahaya")]
        [SerializeField]
        private bool estimateColor = true;

        [SerializeField]
        private bool estimateDirection = true;

        [Tooltip("Menjaga arah sinar utama tetap dari atas agar bayangan selalu jatuh ke ShadowReceiver.")]
        [SerializeField]
        private bool clampLightAboveHorizon = true;

        [Range(0.05f, 0.9f)]
        [SerializeField]
        private float minDownwardY = 0.2f;

        [SerializeField]
        private bool applyAmbientSphericalHarmonics = true;

        private float defaultIntensity = 1f;
        private Color defaultColor = Color.white;
        private Quaternion defaultRotation = Quaternion.Euler(50f, -30f, 0f);
        private AmbientMode defaultAmbientMode;
        private SphericalHarmonicsL2 defaultAmbientProbe;
        private bool modifiedAmbientProbe;

        private float targetIntensity;
        private Color targetColor;
        private Quaternion targetRotation;

        public bool HasReceivedLightData { get; private set; }
        public float CurrentTargetIntensity => targetIntensity;
        public Color CurrentTargetColor => targetColor;
        public Quaternion CurrentTargetRotation => targetRotation;

        private void Awake()
        {
            ResolveReferences();
            CaptureSceneDefaults();
        }

        private void OnEnable()
        {
            ResolveReferences();

            if (cameraManager != null)
            {
                if (autoConfigureCameraLightEstimation)
                {
                    cameraManager.requestedLightEstimation =
                        LightEstimation.AmbientIntensity |
                        LightEstimation.AmbientColor |
                        LightEstimation.MainLightDirection |
                        LightEstimation.MainLightIntensity |
                        LightEstimation.AmbientSphericalHarmonics;
                }

                cameraManager.frameReceived += OnCameraFrameReceived;
            }
        }

        private void OnDisable()
        {
            if (cameraManager != null)
            {
                cameraManager.frameReceived -= OnCameraFrameReceived;
            }

            if (modifiedAmbientProbe)
            {
                RenderSettings.ambientMode = defaultAmbientMode;
                RenderSettings.ambientProbe = defaultAmbientProbe;
                modifiedAmbientProbe = false;
            }
        }

        private void Update()
        {
            if (targetLight == null)
            {
                return;
            }

            float t = 1f - Mathf.Exp(-smoothingSpeed * Time.deltaTime);
            targetLight.intensity = Mathf.Lerp(targetLight.intensity, targetIntensity, t);
            targetLight.color = Color.Lerp(targetLight.color, targetColor, t);
            targetLight.transform.rotation = Quaternion.Slerp(targetLight.transform.rotation, targetRotation, t);
        }

        private void OnCameraFrameReceived(ARCameraFrameEventArgs args)
        {
            ARLightEstimationData data = args.lightEstimation;
            bool receivedAny = false;

            // 1. Intensitas cahaya (fallback ke nilai default jika platform/simulasi mengembalikan null)
            float desiredIntensity = defaultIntensity;
            if (data.averageMainLightBrightness.HasValue)
            {
                desiredIntensity = data.averageMainLightBrightness.Value * intensityMultiplier;
                receivedAny = true;
            }
            else if (data.averageBrightness.HasValue)
            {
                desiredIntensity = data.averageBrightness.Value * intensityMultiplier;
                receivedAny = true;
            }
            else if (data.mainLightIntensityLumens.HasValue)
            {
                desiredIntensity = (data.mainLightIntensityLumens.Value / 1000f) * intensityMultiplier;
                receivedAny = true;
            }

            targetIntensity = Mathf.Clamp(desiredIntensity, minIntensity, Mathf.Max(minIntensity, maxIntensity));

            // 2. Warna atau temperatur cahaya
            if (estimateColor)
            {
                if (data.mainLightColor.HasValue)
                {
                    targetColor = data.mainLightColor.Value;
                    receivedAny = true;
                }
                else if (data.colorCorrection.HasValue)
                {
                    targetColor = data.colorCorrection.Value;
                    receivedAny = true;
                }
                else if (data.averageColorTemperature.HasValue)
                {
                    float kelvin = Mathf.Clamp(data.averageColorTemperature.Value, 1500f, 15000f);
                    targetColor = Mathf.CorrelatedColorTemperatureToRGB(kelvin);
                    receivedAny = true;
                }
                else
                {
                    targetColor = defaultColor;
                }
            }
            else
            {
                targetColor = defaultColor;
            }

            // 3. Arah sinar utama (HDR Light Estimation pada ARCore)
            if (estimateDirection && data.mainLightDirection.HasValue && data.mainLightDirection.Value.sqrMagnitude > 0.0001f)
            {
                Vector3 dir = data.mainLightDirection.Value.normalized;
                if (clampLightAboveHorizon && dir.y > -minDownwardY)
                {
                    dir.y = -minDownwardY;
                    dir.Normalize();
                }

                targetRotation = Quaternion.LookRotation(dir, Vector3.up);
                receivedAny = true;
            }
            else
            {
                targetRotation = defaultRotation;
            }

            // 4. Ambient Spherical Harmonics (opsional jika didukung perangkat)
            if (applyAmbientSphericalHarmonics && data.ambientSphericalHarmonics.HasValue)
            {
                RenderSettings.ambientMode = AmbientMode.Skybox;
                RenderSettings.ambientProbe = data.ambientSphericalHarmonics.Value;
                modifiedAmbientProbe = true;
                receivedAny = true;
            }

            if (receivedAny)
            {
                HasReceivedLightData = true;
            }
        }

        private void ResolveReferences()
        {
            if (cameraManager == null)
            {
                cameraManager = FindFirstObjectByType<ARCameraManager>();
            }

            if (targetLight == null)
            {
                targetLight = GetComponent<Light>();
                if (targetLight == null || targetLight.type != LightType.Directional)
                {
                    Light[] lights = FindObjectsByType<Light>(FindObjectsSortMode.None);
                    for (int i = 0; i < lights.Length; i++)
                    {
                        if (lights[i].type == LightType.Directional)
                        {
                            targetLight = lights[i];
                            break;
                        }
                    }
                }
            }
        }

        private void CaptureSceneDefaults()
        {
            defaultAmbientMode = RenderSettings.ambientMode;
            defaultAmbientProbe = RenderSettings.ambientProbe;

            if (targetLight != null)
            {
                defaultIntensity = Mathf.Clamp(targetLight.intensity, minIntensity, Mathf.Max(minIntensity, maxIntensity));
                defaultColor = targetLight.color;
                defaultRotation = targetLight.transform.rotation;
            }

            targetIntensity = defaultIntensity;
            targetColor = defaultColor;
            targetRotation = defaultRotation;
        }
    }
}
