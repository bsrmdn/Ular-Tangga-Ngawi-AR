using System;
using System.Collections;
using System.Collections.Generic;
using ARNgawi.Core;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.EnhancedTouch;
using UnityEngine.UI;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.ARSubsystems;
using UnityEngine.XR.Templates.AR;
using EnhancedTouch = UnityEngine.InputSystem.EnhancedTouch.Touch;
using InputTouchPhase = UnityEngine.InputSystem.TouchPhase;

namespace ARNgawi.AR
{
    /// <summary>
    /// Helper internal untuk New Input System (EnhancedTouch ref-counted & deteksi UI zero-GC).
    /// </summary>
    internal static class ARInputUtility
    {
        private static int enhancedTouchRefCount;
        private static PointerEventData cachedPointerData;
        private static readonly List<RaycastResult> CachedRaycastResults = new List<RaycastResult>(16);

        public static void AcquireEnhancedTouch()
        {
            if (enhancedTouchRefCount == 0 && !EnhancedTouchSupport.enabled)
            {
                EnhancedTouchSupport.Enable();
            }

            enhancedTouchRefCount++;
        }

        public static void ReleaseEnhancedTouch()
        {
            enhancedTouchRefCount = Mathf.Max(0, enhancedTouchRefCount - 1);
            if (enhancedTouchRefCount == 0 && EnhancedTouchSupport.enabled)
            {
                EnhancedTouchSupport.Disable();
            }
        }

        /// <summary>
        /// Memeriksa apakah koordinat layar mengenai elemen UI Canvas (GraphicRaycaster).
        /// Kompatibel dengan XRUIInputModule, InputSystemUIInputModule, Touch, maupun Mouse Editor.
        /// </summary>
        public static bool IsScreenPointOverUI(Vector2 screenPosition, int pointerId = -1)
        {
            EventSystem eventSystem = EventSystem.current;
            if (eventSystem == null)
            {
                return false;
            }

            if (pointerId >= 0)
            {
                if (eventSystem.IsPointerOverGameObject(pointerId))
                {
                    return true;
                }
            }
            else if (eventSystem.IsPointerOverGameObject())
            {
                return true;
            }

            cachedPointerData ??= new PointerEventData(eventSystem);
            cachedPointerData.Reset();
            cachedPointerData.position = screenPosition;

            CachedRaycastResults.Clear();
            eventSystem.RaycastAll(cachedPointerData, CachedRaycastResults);

            for (int i = 0; i < CachedRaycastResults.Count; i++)
            {
                if (CachedRaycastResults[i].module is GraphicRaycaster)
                {
                    CachedRaycastResults.Clear();
                    return true;
                }
            }

            CachedRaycastResults.Clear();
            return false;
        }
    }

    /// <summary>
    /// Menangani penempatan papan Ular Tangga Ngawi secara markerless di atas horizontal plane AR,
    /// pemasangan ARAnchor, penyembunyian visual plane, dan reset posisi papan tanpa mereset progres game.
    /// </summary>
    public class MarkerlessBoardPlacer : MonoBehaviour
    {
        public const float DefaultBoardAspectRatio = 945f / 668f; // ~1.4147
        public const float DefaultBoardWidth = 0.4244f;
        public const float DefaultBoardHeight = 0.300f;

        private static readonly int PlaneAlphaId = Shader.PropertyToID("_PlaneAlpha");

        [Header("Referensi AR Foundation")]
        [SerializeField]
        private ARPlaneManager planeManager;

        [SerializeField]
        private ARRaycastManager raycastManager;

        [SerializeField]
        private ARAnchorManager anchorManager;

        [SerializeField]
        private Camera arCamera;

        [Header("Referensi Papan")]
        [Tooltip("Root transform papan yang akan ditempatkan ke ARAnchor.")]
        [SerializeField]
        private Transform boardRoot;

        [SerializeField]
        private BoardManager boardManager;

        [Tooltip("Opsional: Renderer quad ShadowCatcher yang memakai ShadowReceiver.mat agar pola titik plane disembunyikan.")]
        [SerializeField]
        private Renderer shadowCatcherRenderer;

        [Header("Pengaturan Penempatan")]
        [SerializeField]
        private bool hideBoardBeforeFirstPlacement = true;

        [Tooltip("Biarkan papan tetap terlihat saat Reset Posisi Papan agar progres & posisi pion tetap tampak.")]
        [SerializeField]
        private bool keepBoardVisibleDuringReset = true;

        [Tooltip("Putar papan menghadap kamera secara horizontal saat pertama diletakkan.")]
        [SerializeField]
        private bool faceCameraOnPlacement = true;

        [SerializeField]
        private bool smoothReposition = true;

        [SerializeField]
        private bool smoothInitialPlacement;

        [Min(1f)]
        [SerializeField]
        private float transitionSmoothSpeed = 12f;

        [Min(2f)]
        [SerializeField]
        private float tapMaxMovePixels = 25f;

        [Min(0.05f)]
        [SerializeField]
        private float tapMaxDuration = 0.45f;

        [Header("Visualisasi Plane (Kompatibel ARPlaneMeshVisualizerFader)")]
        [SerializeField]
        private bool usePlaneFader = true;

        [SerializeField]
        private bool disablePlaneMeshAfterFade = true;

        private readonly List<ARRaycastHit> raycastHits = new List<ARRaycastHit>(8);
        private Transform originalBoardParent;
        private ARAnchor activeAnchor;
        private Coroutine hidePlanesCoroutine;

        private bool hasEverBeenPlaced;
        private bool isPlacingAnchor;
        private bool isTransitioning;
        private Vector3 transitionTargetPos;
        private Quaternion transitionTargetRot;

        // Tracking tap tunggal (EnhancedTouch & Mouse Editor fallback)
        private int activeTapFingerId = -1;
        private Vector2 tapStartPos;
        private float tapStartTime;
        private bool tapStartedOverUI;
        private bool mouseTapTracking;
        private Vector2 mouseStartPos;
        private float mouseStartTime;
        private bool mouseStartedOverUI;

        public bool HasDetectedFirstPlane { get; private set; }
        public bool IsBoardPlaced { get; private set; }
        public bool IsAwaitingPlacement => !IsBoardPlaced;
        public Transform BoardRoot => boardRoot;
        public ARAnchor ActiveAnchor => activeAnchor;

        /// <summary>
        /// Dipicu sekali saat horizontal plane pertama terdeteksi (untuk TutorialManager langkah 1).
        /// </summary>
        public event Action OnFirstPlaneDetected;

        /// <summary>
        /// Dipicu setelah papan berhasil diletakkan dan di-anchor (mengirim Transform boardRoot).
        /// </summary>
        public event Action<Transform> OnBoardPlaced;

        /// <summary>
        /// Dipicu saat user meminta Reset Posisi Papan tanpa mereset progres permainan.
        /// </summary>
        public event Action OnBoardResetRequested;

        private void Awake()
        {
            ResolveReferences();
            ConfigureShadowCatcherMaterial();

            if (boardRoot != null)
            {
                originalBoardParent = boardRoot.parent;
                if (hideBoardBeforeFirstPlacement && !IsBoardPlaced)
                {
                    boardRoot.gameObject.SetActive(false);
                }
            }
        }

        private void OnEnable()
        {
            ARInputUtility.AcquireEnhancedTouch();
            ResolveReferences();

            if (planeManager != null)
            {
                planeManager.requestedDetectionMode = IsBoardPlaced
                    ? PlaneDetectionMode.None
                    : PlaneDetectionMode.Horizontal;

                planeManager.trackablesChanged.AddListener(OnPlanesChanged);
                CheckExistingPlanes();
            }
        }

        private void OnDisable()
        {
            if (planeManager != null)
            {
                planeManager.trackablesChanged.RemoveListener(OnPlanesChanged);
            }

            if (hidePlanesCoroutine != null)
            {
                StopCoroutine(hidePlanesCoroutine);
                hidePlanesCoroutine = null;
            }

            ARInputUtility.ReleaseEnhancedTouch();
        }

        private void Update()
        {
            UpdateSmoothTransition();

            if (IsBoardPlaced || isPlacingAnchor)
            {
                return;
            }

            ProcessPlacementTapInput();
        }

        /// <summary>
        /// Melepas ARAnchor aktif, menampilkan kembali visual plane, dan mengizinkan user memindahkan
        /// papan ke posisi baru TANPA mereset state BoardManager maupun posisi pion di GameManager.
        /// </summary>
        public void ResetBoardPlacement()
        {
            if (isPlacingAnchor)
            {
                return;
            }

            CancelTransition();
            ResetTapTracking();

            if (hidePlanesCoroutine != null)
            {
                StopCoroutine(hidePlanesCoroutine);
                hidePlanesCoroutine = null;
            }

            ReleaseActiveAnchorSafely();

            if (boardRoot != null && keepBoardVisibleDuringReset && hasEverBeenPlaced)
            {
                boardRoot.gameObject.SetActive(true);
            }

            IsBoardPlaced = false;

            if (planeManager != null)
            {
                planeManager.requestedDetectionMode = PlaneDetectionMode.Horizontal;
            }

            SetPlanesVisualVisible(true);
            OnBoardResetRequested?.Invoke();
        }

        /// <summary>
        /// Menghentikan interpolasi transisi (dipanggil misalnya saat BoardGestureController mengambil alih).
        /// </summary>
        public void CancelTransition()
        {
            isTransitioning = false;
        }

        /// <summary>
        /// Menampilkan atau menyembunyikan seluruh visual ARPlane secara kompatibel dengan ARPlaneMeshVisualizerFader.
        /// </summary>
        public void SetPlanesVisualVisible(bool visible)
        {
            if (planeManager == null)
            {
                return;
            }

            if (hidePlanesCoroutine != null)
            {
                StopCoroutine(hidePlanesCoroutine);
                hidePlanesCoroutine = null;
            }

            float maxFadeDuration = 0f;

            foreach (ARPlane plane in planeManager.trackables)
            {
                if (plane == null)
                {
                    continue;
                }

                if (visible)
                {
                    ApplyPlaneVisibilityImmediate(plane, true);
                    if (usePlaneFader && plane.TryGetComponent(out ARPlaneMeshVisualizerFader fader))
                    {
                        fader.visualizeSurfaces = true;
                    }
                }
                else
                {
                    if (usePlaneFader && plane.TryGetComponent(out ARPlaneMeshVisualizerFader fader))
                    {
                        fader.visualizeSurfaces = false;
                        float fadeDuration = 1f / Mathf.Max(0.1f, fader.fadeSpeed);
                        if (fadeDuration > maxFadeDuration)
                        {
                            maxFadeDuration = fadeDuration;
                        }
                    }
                    else
                    {
                        ApplyPlaneVisibilityImmediate(plane, false);
                    }
                }
            }

            if (!visible && disablePlaneMeshAfterFade && maxFadeDuration > 0f)
            {
                hidePlanesCoroutine = StartCoroutine(DisablePlanesAfterFadeRoutine(maxFadeDuration + 0.1f));
            }
        }

        private void ProcessPlacementTapInput()
        {
            var activeTouches = EnhancedTouch.activeTouches;
            if (activeTouches.Count > 0)
            {
                mouseTapTracking = false;

                if (activeTouches.Count > 1)
                {
                    activeTapFingerId = -1;
                    return;
                }

                EnhancedTouch touch = activeTouches[0];
                if (touch.phase == InputTouchPhase.Began)
                {
                    activeTapFingerId = touch.finger.index;
                    tapStartPos = touch.screenPosition;
                    tapStartTime = Time.unscaledTime;
                    tapStartedOverUI = ARInputUtility.IsScreenPointOverUI(touch.screenPosition, touch.touchId);
                }
                else if (touch.phase == InputTouchPhase.Ended && touch.finger.index == activeTapFingerId)
                {
                    float duration = Time.unscaledTime - tapStartTime;
                    float moveDist = Vector2.Distance(tapStartPos, touch.screenPosition);
                    bool overUI = tapStartedOverUI || ARInputUtility.IsScreenPointOverUI(touch.screenPosition, touch.touchId);

                    activeTapFingerId = -1;

                    if (!overUI && duration <= tapMaxDuration && moveDist <= tapMaxMovePixels)
                    {
                        TryPlaceBoardAtScreenPosition(touch.screenPosition);
                    }
                }
                else if (touch.phase == InputTouchPhase.Canceled)
                {
                    activeTapFingerId = -1;
                }

                return;
            }

            // Dukungan klik mouse via New Input System untuk pengujian XR Simulation di Unity Editor
            Mouse mouse = Mouse.current;
            if (mouse == null)
            {
                return;
            }

            if (mouse.leftButton.wasPressedThisFrame)
            {
                Vector2 pos = mouse.position.ReadValue();
                mouseTapTracking = true;
                mouseStartPos = pos;
                mouseStartTime = Time.unscaledTime;
                mouseStartedOverUI = ARInputUtility.IsScreenPointOverUI(pos);
            }
            else if (mouseTapTracking && mouse.leftButton.wasReleasedThisFrame)
            {
                Vector2 pos = mouse.position.ReadValue();
                float duration = Time.unscaledTime - mouseStartTime;
                float moveDist = Vector2.Distance(mouseStartPos, pos);
                bool overUI = mouseStartedOverUI || ARInputUtility.IsScreenPointOverUI(pos);

                mouseTapTracking = false;

                if (!overUI && duration <= tapMaxDuration && moveDist <= tapMaxMovePixels)
                {
                    TryPlaceBoardAtScreenPosition(pos);
                }
            }
        }

        private void TryPlaceBoardAtScreenPosition(Vector2 screenPosition)
        {
            if (raycastManager == null || boardRoot == null)
            {
                Debug.LogWarning("[MarkerlessBoardPlacer] ARRaycastManager atau boardRoot belum terpasang.", this);
                return;
            }

            raycastHits.Clear();
            if (!raycastManager.Raycast(screenPosition, raycastHits, TrackableType.PlaneWithinPolygon))
            {
                return;
            }

            for (int i = 0; i < raycastHits.Count; i++)
            {
                ARRaycastHit hit = raycastHits[i];
                if (!IsHorizontalHit(hit))
                {
                    continue;
                }

                Pose targetPose = ComputeBoardPose(hit.pose);
                _ = PlaceBoardAtPoseAsync(targetPose);
                return;
            }
        }

        private async Awaitable PlaceBoardAtPoseAsync(Pose targetPose)
        {
            isPlacingAnchor = true;

            try
            {
                ReleaseActiveAnchorSafely();

                ARAnchor createdAnchor = null;
                if (anchorManager != null && anchorManager.enabled && anchorManager.subsystem != null)
                {
                    var result = await anchorManager.TryAddAnchorAsync(targetPose);
                    if (this == null || boardRoot == null)
                    {
                        return;
                    }

                    if (result.status.IsSuccess() && result.value != null)
                    {
                        createdAnchor = result.value;
                    }
                    else
                    {
                        Debug.LogWarning($"[MarkerlessBoardPlacer] TryAddAnchorAsync gagal ({result.status}). Fallback ke ARAnchor komponen.");
                    }
                }

                if (this == null || boardRoot == null)
                {
                    return;
                }

                if (createdAnchor != null)
                {
                    activeAnchor = createdAnchor;
                }
                else
                {
                    GameObject fallbackAnchorGo = new GameObject("NgawiBoard_Anchor");
                    fallbackAnchorGo.transform.SetPositionAndRotation(targetPose.position, targetPose.rotation);
                    activeAnchor = fallbackAnchorGo.AddComponent<ARAnchor>();
                }

                bool shouldSmooth = hasEverBeenPlaced ? smoothReposition : smoothInitialPlacement;
                if (!boardRoot.gameObject.activeSelf)
                {
                    boardRoot.gameObject.SetActive(true);
                    shouldSmooth = false;
                }

                boardRoot.SetParent(activeAnchor.transform, true);

                if (shouldSmooth)
                {
                    transitionTargetPos = targetPose.position;
                    transitionTargetRot = targetPose.rotation;
                    isTransitioning = true;
                }
                else
                {
                    isTransitioning = false;
                    boardRoot.SetPositionAndRotation(targetPose.position, targetPose.rotation);
                }

                if (boardManager != null)
                {
                    boardManager.SetBoardRoot(boardRoot);
                }

                IsBoardPlaced = true;
                hasEverBeenPlaced = true;

                SetPlanesVisualVisible(false);
                if (planeManager != null)
                {
                    planeManager.requestedDetectionMode = PlaneDetectionMode.None;
                }

                OnBoardPlaced?.Invoke(boardRoot);
            }
            finally
            {
                isPlacingAnchor = false;
            }
        }

        private void UpdateSmoothTransition()
        {
            if (!isTransitioning || boardRoot == null)
            {
                return;
            }

            Vector3 targetPos = activeAnchor != null ? activeAnchor.transform.position : transitionTargetPos;
            Quaternion targetRot = activeAnchor != null ? activeAnchor.transform.rotation : transitionTargetRot;

            float t = 1f - Mathf.Exp(-transitionSmoothSpeed * Time.deltaTime);
            boardRoot.position = Vector3.Lerp(boardRoot.position, targetPos, t);
            boardRoot.rotation = Quaternion.Slerp(boardRoot.rotation, targetRot, t);

            if ((boardRoot.position - targetPos).sqrMagnitude < 0.000001f &&
                Quaternion.Angle(boardRoot.rotation, targetRot) < 0.2f)
            {
                boardRoot.SetPositionAndRotation(targetPos, targetRot);
                isTransitioning = false;
            }
        }

        private void ReleaseActiveAnchorSafely()
        {
            if (boardRoot != null && activeAnchor != null && boardRoot.parent == activeAnchor.transform)
            {
                boardRoot.SetParent(originalBoardParent, true);
            }

            if (activeAnchor != null)
            {
                if (anchorManager != null && anchorManager.enabled && anchorManager.subsystem != null)
                {
                    if (!anchorManager.TryRemoveAnchor(activeAnchor) && activeAnchor != null)
                    {
                        Destroy(activeAnchor.gameObject);
                    }
                }
                else
                {
                    Destroy(activeAnchor.gameObject);
                }

                activeAnchor = null;
            }
        }

        private Pose ComputeBoardPose(Pose hitPose)
        {
            Quaternion rot = Quaternion.identity;

            if (faceCameraOnPlacement && arCamera != null)
            {
                Vector3 awayFromCamera = hitPose.position - arCamera.transform.position;
                awayFromCamera.y = 0f;
                if (awayFromCamera.sqrMagnitude > 0.0001f)
                {
                    rot = Quaternion.LookRotation(awayFromCamera.normalized, Vector3.up);
                }
            }
            else if (hasEverBeenPlaced && boardRoot != null)
            {
                rot = Quaternion.Euler(0f, boardRoot.eulerAngles.y, 0f);
            }

            return new Pose(hitPose.position, rot);
        }

        private bool IsHorizontalHit(ARRaycastHit hit)
        {
            if (planeManager != null)
            {
                ARPlane plane = hit.trackable as ARPlane ?? planeManager.GetPlane(hit.trackableId);
                if (plane != null)
                {
                    return plane.alignment == PlaneAlignment.HorizontalUp;
                }
            }

            return (hit.pose.rotation * Vector3.up).y > 0.7f;
        }

        private void OnPlanesChanged(ARTrackablesChangedEventArgs<ARPlane> eventArgs)
        {
            bool shouldShow = !IsBoardPlaced;
            bool newlyDetectedHorizontal = false;

            for (int i = 0; i < eventArgs.added.Count; i++)
            {
                ARPlane plane = eventArgs.added[i];
                if (plane == null)
                {
                    continue;
                }

                ApplyPlaneVisibilityImmediate(plane, shouldShow);
                if (usePlaneFader && plane.TryGetComponent(out ARPlaneMeshVisualizerFader fader))
                {
                    fader.visualizeSurfaces = shouldShow;
                }

                if (plane.alignment == PlaneAlignment.HorizontalUp)
                {
                    newlyDetectedHorizontal = true;
                }
            }

            if (!HasDetectedFirstPlane && newlyDetectedHorizontal)
            {
                NotifyFirstPlaneDetected();
            }
        }

        private void CheckExistingPlanes()
        {
            if (planeManager == null || HasDetectedFirstPlane)
            {
                return;
            }

            foreach (ARPlane plane in planeManager.trackables)
            {
                if (plane != null && plane.alignment == PlaneAlignment.HorizontalUp)
                {
                    NotifyFirstPlaneDetected();
                    break;
                }
            }
        }

        private void NotifyFirstPlaneDetected()
        {
            if (HasDetectedFirstPlane)
            {
                return;
            }

            HasDetectedFirstPlane = true;
            OnFirstPlaneDetected?.Invoke();
        }

        private IEnumerator DisablePlanesAfterFadeRoutine(float delay)
        {
            yield return new WaitForSeconds(delay);
            hidePlanesCoroutine = null;

            if (planeManager == null || IsBoardPlaced == false)
            {
                yield break;
            }

            foreach (ARPlane plane in planeManager.trackables)
            {
                if (plane != null)
                {
                    ApplyPlaneVisibilityImmediate(plane, false);
                }
            }
        }

        private static void ApplyPlaneVisibilityImmediate(ARPlane plane, bool visible)
        {
            if (plane.TryGetComponent(out ARPlaneMeshVisualizer meshVisualizer))
            {
                meshVisualizer.enabled = visible;
            }

            if (plane.TryGetComponent(out MeshRenderer meshRenderer))
            {
                meshRenderer.enabled = visible;
            }

            if (plane.TryGetComponent(out LineRenderer lineRenderer))
            {
                lineRenderer.enabled = visible;
            }
        }

        private void ConfigureShadowCatcherMaterial()
        {
            if (shadowCatcherRenderer == null)
            {
                return;
            }

            // Matikan visual dot grid pada ShadowReceiver.mat agar hanya menampilkan bayangan pion & papan.
            var block = new MaterialPropertyBlock();
            shadowCatcherRenderer.GetPropertyBlock(block);
            block.SetFloat(PlaneAlphaId, 0f);
            shadowCatcherRenderer.SetPropertyBlock(block);
        }

        private void ResolveReferences()
        {
            if (planeManager == null)
            {
                planeManager = FindFirstObjectByType<ARPlaneManager>();
            }

            if (raycastManager == null)
            {
                raycastManager = FindFirstObjectByType<ARRaycastManager>();
            }

            if (anchorManager == null)
            {
                anchorManager = FindFirstObjectByType<ARAnchorManager>();
            }

            if (arCamera == null)
            {
                arCamera = Camera.main;
            }

            if (boardManager == null)
            {
                boardManager = boardRoot != null
                    ? boardRoot.GetComponentInChildren<BoardManager>(true)
                    : FindFirstObjectByType<BoardManager>();
            }

            if (boardRoot == null && boardManager != null)
            {
                boardRoot = boardManager.BoardRoot;
            }
        }

        private void ResetTapTracking()
        {
            activeTapFingerId = -1;
            mouseTapTracking = false;
        }

        [ContextMenu("Test: Reset Posisi Papan")]
        private void EditorTestResetBoardPlacement()
        {
            if (!Application.isPlaying)
            {
                Debug.LogWarning("[MarkerlessBoardPlacer] Jalankan di Play Mode.");
                return;
            }

            ResetBoardPlacement();
        }

        [ContextMenu("Test: Tampilkan Visual Plane")]
        private void EditorTestShowPlanes()
        {
            SetPlanesVisualVisible(true);
        }
    }
}
