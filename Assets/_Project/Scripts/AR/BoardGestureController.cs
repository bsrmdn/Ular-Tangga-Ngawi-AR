using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.ARSubsystems;
using EnhancedTouch = UnityEngine.InputSystem.EnhancedTouch.Touch;
using InputTouchPhase = UnityEngine.InputSystem.TouchPhase;

namespace ARNgawi.AR
{
    /// <summary>
    /// Mengendalikan gestur EnhancedTouch (1 jari drag, 2 jari putar sumbu Y, 2 jari pinch skala seragam)
    /// pada boardRoot setelah papan terpasang dan dalam kondisi tidak terkunci.
    /// </summary>
    public class BoardGestureController : MonoBehaviour
    {
        [Header("Referensi")]
        [SerializeField]
        private MarkerlessBoardPlacer boardPlacer;

        [SerializeField]
        private ARRaycastManager raycastManager;

        [SerializeField]
        private Camera arCamera;

        [SerializeField]
        private Transform boardRoot;

        [Header("Gestur 1 Jari: Geser Posisi (Drag)")]
        [SerializeField]
        private bool allowDrag = true;

        [Tooltip("Jika aktif, drag mencoba ARRaycast ke horizontal plane terlebih dahulu sebelum fallback bidang Y papan.")]
        [SerializeField]
        private bool useARPlaneRaycastForDrag = true;

        [Min(0f)]
        [SerializeField]
        private float dragStartThresholdPixels = 6f;

        [Min(1f)]
        [SerializeField]
        private float dragSmoothSpeed = 16f;

        [Min(0.5f)]
        [SerializeField]
        private float maxDragDistanceFromCamera = 5f;

        [Header("Gestur 2 Jari: Putar & Skala Seragam (Rasio 1.4147 Terjaga)")]
        [SerializeField]
        private bool allowRotate = true;

        [Min(0.1f)]
        [SerializeField]
        private float rotationSensitivity = 1f;

        [Min(0f)]
        [SerializeField]
        private float twistDeadzoneDegrees = 0.25f;

        [SerializeField]
        private bool allowScale = true;

        [Min(0.1f)]
        [SerializeField]
        private float minScale = 0.5f;

        [Min(0.2f)]
        [SerializeField]
        private float maxScale = 2.5f;

        [Min(0.1f)]
        [SerializeField]
        private float scaleSensitivity = 1f;

        [Min(5f)]
        [SerializeField]
        private float minPinchSeparationPixels = 10f;

        [Header("Kunci Papan")]
        [SerializeField]
        private bool startLocked;

        [SerializeField]
        private bool unlockOnBoardReset = true;

        private readonly List<ARRaycastHit> raycastHits = new List<ARRaycastHit>(8);
        private readonly List<EnhancedTouch> validTouches = new List<EnhancedTouch>(4);
        private readonly HashSet<int> uiBlockedTouchIds = new HashSet<int>();
        private readonly List<int> staleBlockedIds = new List<int>(4);

        private Vector3 baseBoardScale = Vector3.one;
        private bool hasCapturedBaseScale;

        private int lastValidTouchCount;
        private int activeDragTouchId = -1;
        private Vector2 dragStartScreenPos;
        private bool isDragging;
        private Vector3 dragWorldOffset;
        private Vector3 dragTargetWorldPos;
        private bool hasDragTarget;

        private float prevPinchDistance;
        private float prevTwistAngle;
        private bool twoFingerInitialized;
        private bool adjustedInCurrentGesture;

        public bool IsLocked { get; private set; }
        public float CurrentScaleMultiplier { get; private set; } = 1f;

        /// <summary>
        /// Dipicu saat status kunci papan berubah (true = terkunci, false = terbuka).
        /// </summary>
        public event Action<bool> OnLockStateChanged;

        /// <summary>
        /// Dipicu saat user selesai/sedang menggeser, memutar, atau menskalakan papan (untuk TutorialManager).
        /// </summary>
        public event Action OnBoardAdjusted;

        private void Awake()
        {
            ResolveReferences();
            CaptureBaseScaleIfReady();
            IsLocked = startLocked;
        }

        private void OnEnable()
        {
            ARInputUtility.AcquireEnhancedTouch();
            ResolveReferences();
            CaptureBaseScaleIfReady();

            if (boardPlacer != null)
            {
                boardPlacer.OnBoardPlaced += HandleBoardPlaced;
                boardPlacer.OnBoardResetRequested += HandleBoardResetRequested;
            }
        }

        private void OnDisable()
        {
            if (boardPlacer != null)
            {
                boardPlacer.OnBoardPlaced -= HandleBoardPlaced;
                boardPlacer.OnBoardResetRequested -= HandleBoardResetRequested;
            }

            ResetGestureTracking();
            uiBlockedTouchIds.Clear();
            ARInputUtility.ReleaseEnhancedTouch();
        }

        private void Update()
        {
            UpdateUIBlockedTouches();

            if (boardRoot == null || IsLocked)
            {
                ResetGestureTracking();
                return;
            }

            if (boardPlacer != null && !boardPlacer.IsBoardPlaced)
            {
                ResetGestureTracking();
                return;
            }

            CollectValidTouches();

            if (validTouches.Count != lastValidTouchCount)
            {
                ResetGestureTracking();
                lastValidTouchCount = validTouches.Count;
            }

            if (validTouches.Count == 1)
            {
                ProcessSingleFingerDrag(validTouches[0]);
            }
            else if (validTouches.Count >= 2)
            {
                ProcessTwoFingerRotateAndScale(validTouches[0], validTouches[1]);
            }
        }

        /// <summary>
        /// Membalik status Lock/Unlock manipulasi gestur papan.
        /// </summary>
        public void ToggleLock()
        {
            SetLocked(!IsLocked);
        }

        /// <summary>
        /// Mengatur status Lock/Unlock gestur papan secara eksplisit.
        /// </summary>
        public void SetLocked(bool locked)
        {
            if (IsLocked == locked)
            {
                return;
            }

            IsLocked = locked;
            if (IsLocked)
            {
                ResetGestureTracking();
            }

            OnLockStateChanged?.Invoke(IsLocked);
        }

        /// <summary>
        /// Mengembalikan skala papan ke 1x (tetap mempertahankan rasio papan 1.4147).
        /// </summary>
        public void ResetScale()
        {
            CaptureBaseScaleIfReady();
            CurrentScaleMultiplier = 1f;
            if (boardRoot != null)
            {
                boardRoot.localScale = baseBoardScale;
            }
        }

        private void ProcessSingleFingerDrag(EnhancedTouch touch)
        {
            if (!allowDrag || arCamera == null)
            {
                return;
            }

            if (activeDragTouchId != touch.touchId)
            {
                activeDragTouchId = touch.touchId;
                dragStartScreenPos = touch.screenPosition;
                isDragging = false;
                hasDragTarget = false;
            }

            if (!isDragging)
            {
                if (Vector2.Distance(dragStartScreenPos, touch.screenPosition) < dragStartThresholdPixels)
                {
                    return;
                }

                if (!TryGetHorizontalPoint(touch.screenPosition, out Vector3 grabWorldPoint))
                {
                    return;
                }

                isDragging = true;
                dragWorldOffset = boardRoot.position - grabWorldPoint;
                dragTargetWorldPos = boardRoot.position;
                hasDragTarget = true;
                boardPlacer?.CancelTransition();
            }

            if (TryGetHorizontalPoint(touch.screenPosition, out Vector3 currentWorldPoint))
            {
                Vector3 desiredPos = currentWorldPoint + dragWorldOffset;
                desiredPos.y = currentWorldPoint.y + dragWorldOffset.y;

                // Batasi jarak agar papan tidak terlempar terlalu jauh saat sudut pandang kamera sangat landai.
                Vector3 camPos = arCamera.transform.position;
                Vector3 offsetFromCam = desiredPos - camPos;
                offsetFromCam.y = 0f;
                if (offsetFromCam.magnitude > maxDragDistanceFromCamera)
                {
                    offsetFromCam = offsetFromCam.normalized * maxDragDistanceFromCamera;
                    desiredPos.x = camPos.x + offsetFromCam.x;
                    desiredPos.z = camPos.z + offsetFromCam.z;
                }

                dragTargetWorldPos = desiredPos;
                hasDragTarget = true;
                NotifyBoardAdjustedOnce();
            }

            if (hasDragTarget)
            {
                float t = 1f - Mathf.Exp(-dragSmoothSpeed * Time.deltaTime);
                boardRoot.position = Vector3.Lerp(boardRoot.position, dragTargetWorldPos, t);
            }
        }

        private void ProcessTwoFingerRotateAndScale(EnhancedTouch touchA, EnhancedTouch touchB)
        {
            Vector2 posA = touchA.screenPosition;
            Vector2 posB = touchB.screenPosition;
            Vector2 deltaVec = posB - posA;
            float distance = deltaVec.magnitude;
            float angleDeg = Mathf.Atan2(deltaVec.y, deltaVec.x) * Mathf.Rad2Deg;

            if (!twoFingerInitialized)
            {
                prevPinchDistance = Mathf.Max(distance, minPinchSeparationPixels);
                prevTwistAngle = angleDeg;
                twoFingerInitialized = true;
                return;
            }

            boardPlacer?.CancelTransition();
            bool modified = false;

            if (allowRotate)
            {
                float angleDelta = Mathf.DeltaAngle(prevTwistAngle, angleDeg);
                if (Mathf.Abs(angleDelta) >= twistDeadzoneDegrees)
                {
                    boardRoot.Rotate(Vector3.up, -angleDelta * rotationSensitivity, Space.World);
                    modified = true;
                }
            }

            if (allowScale && prevPinchDistance >= minPinchSeparationPixels && distance >= minPinchSeparationPixels)
            {
                CaptureBaseScaleIfReady();
                float ratio = distance / prevPinchDistance;
                float adjustedRatio = Mathf.Lerp(1f, ratio, scaleSensitivity);
                float nextScale = Mathf.Clamp(CurrentScaleMultiplier * adjustedRatio, minScale, Mathf.Max(minScale, maxScale));

                if (!Mathf.Approximately(nextScale, CurrentScaleMultiplier))
                {
                    CurrentScaleMultiplier = nextScale;
                    boardRoot.localScale = baseBoardScale * CurrentScaleMultiplier;
                    modified = true;
                }
            }

            prevPinchDistance = Mathf.Max(distance, minPinchSeparationPixels);
            prevTwistAngle = angleDeg;

            if (modified)
            {
                NotifyBoardAdjustedOnce();
            }
        }

        private bool TryGetHorizontalPoint(Vector2 screenPosition, out Vector3 worldPoint)
        {
            if (useARPlaneRaycastForDrag && raycastManager != null)
            {
                raycastHits.Clear();
                if (raycastManager.Raycast(screenPosition, raycastHits, TrackableType.PlaneWithinPolygon))
                {
                    for (int i = 0; i < raycastHits.Count; i++)
                    {
                        ARRaycastHit hit = raycastHits[i];
                        if ((hit.pose.rotation * Vector3.up).y > 0.7f)
                        {
                            worldPoint = hit.pose.position;
                            return true;
                        }
                    }
                }
            }

            if (arCamera != null && boardRoot != null)
            {
                Ray ray = arCamera.ScreenPointToRay(screenPosition);
                Plane boardPlane = new Plane(Vector3.up, new Vector3(0f, boardRoot.position.y, 0f));
                if (boardPlane.Raycast(ray, out float enter) && enter > 0f && enter < 25f)
                {
                    worldPoint = ray.GetPoint(enter);
                    return true;
                }
            }

            worldPoint = Vector3.zero;
            return false;
        }

        private void UpdateUIBlockedTouches()
        {
            var activeTouches = EnhancedTouch.activeTouches;

            for (int i = 0; i < activeTouches.Count; i++)
            {
                EnhancedTouch touch = activeTouches[i];
                if (touch.phase == InputTouchPhase.Began)
                {
                    if (ARInputUtility.IsScreenPointOverUI(touch.screenPosition, touch.touchId))
                    {
                        uiBlockedTouchIds.Add(touch.touchId);
                    }
                    else
                    {
                        uiBlockedTouchIds.Remove(touch.touchId);
                    }
                }
                else if (touch.ended)
                {
                    uiBlockedTouchIds.Remove(touch.touchId);
                }
            }

            // Bersihkan ID yang sudah tidak aktif lagi jika ada touch yang hilang tanpa event Ended.
            if (uiBlockedTouchIds.Count > 0)
            {
                staleBlockedIds.Clear();
                foreach (int id in uiBlockedTouchIds)
                {
                    bool stillActive = false;
                    for (int i = 0; i < activeTouches.Count; i++)
                    {
                        if (activeTouches[i].touchId == id)
                        {
                            stillActive = true;
                            break;
                        }
                    }

                    if (!stillActive)
                    {
                        staleBlockedIds.Add(id);
                    }
                }

                for (int i = 0; i < staleBlockedIds.Count; i++)
                {
                    uiBlockedTouchIds.Remove(staleBlockedIds[i]);
                }
            }
        }

        private void CollectValidTouches()
        {
            validTouches.Clear();
            var activeTouches = EnhancedTouch.activeTouches;

            for (int i = 0; i < activeTouches.Count; i++)
            {
                EnhancedTouch touch = activeTouches[i];
                if (!touch.ended && !uiBlockedTouchIds.Contains(touch.touchId))
                {
                    validTouches.Add(touch);
                }
            }
        }

        private void HandleBoardPlaced(Transform placedRoot)
        {
            if (placedRoot != null)
            {
                boardRoot = placedRoot;
            }

            CaptureBaseScaleIfReady();
            ResetGestureTracking();
        }

        private void HandleBoardResetRequested()
        {
            ResetGestureTracking();
            if (unlockOnBoardReset && IsLocked)
            {
                SetLocked(false);
            }
        }

        private void CaptureBaseScaleIfReady()
        {
            if (hasCapturedBaseScale || boardRoot == null)
            {
                return;
            }

            Vector3 currentScale = boardRoot.localScale;
            baseBoardScale = currentScale.sqrMagnitude > 0.00001f ? currentScale : Vector3.one;
            hasCapturedBaseScale = true;
        }

        private void NotifyBoardAdjustedOnce()
        {
            if (adjustedInCurrentGesture)
            {
                return;
            }

            adjustedInCurrentGesture = true;
            OnBoardAdjusted?.Invoke();
        }

        private void ResetGestureTracking()
        {
            activeDragTouchId = -1;
            isDragging = false;
            hasDragTarget = false;
            twoFingerInitialized = false;
            adjustedInCurrentGesture = false;
            lastValidTouchCount = 0;
        }

        private void ResolveReferences()
        {
            if (boardPlacer == null)
            {
                boardPlacer = FindFirstObjectByType<MarkerlessBoardPlacer>();
            }

            if (raycastManager == null)
            {
                raycastManager = FindFirstObjectByType<ARRaycastManager>();
            }

            if (arCamera == null)
            {
                arCamera = Camera.main;
            }

            if (boardRoot == null && boardPlacer != null)
            {
                boardRoot = boardPlacer.BoardRoot;
            }
        }

        private void OnValidate()
        {
            if (maxScale < minScale)
            {
                maxScale = minScale;
            }
        }

        [ContextMenu("Test: Toggle Lock Board")]
        private void EditorTestToggleLock()
        {
            ToggleLock();
            Debug.Log($"[BoardGestureController] IsLocked = {IsLocked}");
        }

        [ContextMenu("Test: Reset Skala Papan")]
        private void EditorTestResetScale()
        {
            ResetScale();
        }
    }
}
