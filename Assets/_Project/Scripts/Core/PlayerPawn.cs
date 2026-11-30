using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace ARNgawi.Core
{
    /// <summary>
    /// Komponen pion pemain yang selalu bergerak dalam koordinat lokal terhadap BoardManager.BoardRoot.
    /// </summary>
    public class PlayerPawn : MonoBehaviour
    {
        [Header("Pengaturan Animasi")]
        [Min(0.05f)]
        [SerializeField]
        private float stepDuration = 0.22f;

        [Tooltip("Tinggi loncatan per langkah relatif terhadap ukuran kotak papan.")]
        [Range(0.1f, 2f)]
        [SerializeField]
        private float hopHeightRatio = 0.55f;

        [Min(0.15f)]
        [SerializeField]
        private float linkMoveDuration = 0.75f;

        [Tooltip("Amplitudo liukan saat meluncur menuruni ular, relatif terhadap ukuran kotak.")]
        [Range(0f, 1f)]
        [SerializeField]
        private float snakeWiggleRatio = 0.25f;

        [SerializeField]
        private Renderer visualRenderer;

        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int ColorId = Shader.PropertyToID("_Color");

        private BoardManager boardManager;
        private MaterialPropertyBlock propertyBlock;
        private Coroutine activeSubRoutine;

        public int PlayerId { get; private set; }
        public string PlayerName { get; private set; }
        public bool IsBot { get; private set; }
        public Color PawnColor { get; private set; }
        public int CurrentTile { get; private set; } = 1;
        public bool IsMoving { get; private set; }
        public int QuizzesAnswered { get; private set; }
        public int QuizzesCorrect { get; private set; }

        /// <summary>
        /// Menginisialisasi pion, memindahkannya ke parent BoardRoot, menerapkan warna, dan menaruhnya di kotak awal.
        /// </summary>
        public void Initialize(
            int playerId,
            string playerName,
            bool isBot,
            Color color,
            BoardManager manager,
            int startTile = 1,
            int slotIndex = 0,
            int totalInTile = 1)
        {
            PlayerId = playerId;
            PlayerName = string.IsNullOrWhiteSpace(playerName) ? $"Pemain {playerId + 1}" : playerName.Trim();
            IsBot = isBot;
            PawnColor = color;
            boardManager = manager;
            QuizzesAnswered = 0;
            QuizzesCorrect = 0;

            if (boardManager != null && boardManager.BoardRoot != null)
            {
                transform.SetParent(boardManager.BoardRoot, false);
            }

            ApplyColor(color);
            SetTileImmediate(startTile, slotIndex, totalInTile);
        }

        /// <summary>
        /// Mengembalikan atau menyinkronkan statistik kuis dari data simpanan lokal.
        /// </summary>
        public void SetQuizStats(int answered, int correct)
        {
            QuizzesAnswered = Mathf.Max(0, answered);
            QuizzesCorrect = Mathf.Clamp(correct, 0, QuizzesAnswered);
        }

        /// <summary>
        /// Mencatat hasil kuis pemain untuk sesi saat ini.
        /// </summary>
        public void RecordQuizResult(bool isCorrect)
        {
            QuizzesAnswered++;
            if (isCorrect)
            {
                QuizzesCorrect++;
            }
        }

        /// <summary>
        /// Menempatkan pion langsung pada kotak tujuan tanpa animasi.
        /// </summary>
        public void SetTileImmediate(int tileNumber, int slotIndex = 0, int totalInTile = 1)
        {
            StopMovement();
            CurrentTile = Mathf.Clamp(tileNumber, 0, BoardConfig.TotalTiles);
            if (boardManager != null)
            {
                transform.localPosition = boardManager.GetTileLocalPosition(CurrentTile, slotIndex, totalInTile);
            }
        }

        /// <summary>
        /// Menyesuaikan posisi pion secara halus di dalam kotak yang sama saat ada pion lain masuk/keluar.
        /// </summary>
        public void RepositionInTile(int slotIndex, int totalInTile, float duration = 0.15f)
        {
            if (boardManager == null || IsMoving)
            {
                return;
            }

            Vector3 targetLocal = boardManager.GetTileLocalPosition(CurrentTile, slotIndex, totalInTile);
            if ((transform.localPosition - targetLocal).sqrMagnitude < 0.000001f)
            {
                return;
            }

            if (activeSubRoutine != null)
            {
                StopCoroutine(activeSubRoutine);
            }

            activeSubRoutine = StartCoroutine(SmoothShiftRoutine(targetLocal, duration));
        }

        /// <summary>
        /// Menggerakkan pion melompat langkah demi langkah mengikuti daftar kotak dalam koordinat lokal papan.
        /// </summary>
        public IEnumerator MoveAlongPathRoutine(
            IReadOnlyList<int> tilePath,
            Func<int, Vector3> resolveLocalTarget,
            Action<int> onStepReached = null)
        {
            if (boardManager == null || tilePath == null || tilePath.Count == 0)
            {
                yield break;
            }

            if (activeSubRoutine != null)
            {
                StopCoroutine(activeSubRoutine);
                activeSubRoutine = null;
            }

            IsMoving = true;
            Vector3 upNormal = boardManager.GetLocalSurfaceNormal();
            Vector2 cellSize = boardManager.GetCellSizeLocal();
            float hopHeight = Mathf.Min(cellSize.x, cellSize.y) * hopHeightRatio;

            for (int i = 0; i < tilePath.Count; i++)
            {
                int nextTile = tilePath[i];
                Vector3 startPos = transform.localPosition;
                Vector3 endPos = resolveLocalTarget != null
                    ? resolveLocalTarget(nextTile)
                    : boardManager.GetTileLocalPosition(nextTile);

                RotateTowardLocal(endPos - startPos, upNormal);

                float elapsed = 0f;
                while (elapsed < stepDuration)
                {
                    elapsed += Time.deltaTime;
                    float t = Mathf.Clamp01(elapsed / stepDuration);
                    float arc = Mathf.Sin(t * Mathf.PI) * hopHeight;
                    transform.localPosition = Vector3.Lerp(startPos, endPos, t) + (upNormal * arc);
                    yield return null;
                }

                transform.localPosition = endPos;
                CurrentTile = nextTile;
                onStepReached?.Invoke(nextTile);
            }

            IsMoving = false;
        }

        /// <summary>
        /// Menggerakkan pion menaiki tangga atau meluncur menuruni ular dalam koordinat lokal papan.
        /// </summary>
        public IEnumerator MoveByLinkRoutine(int targetTile, BoardLinkType linkType, Vector3 targetLocalPos)
        {
            if (boardManager == null)
            {
                CurrentTile = targetTile;
                yield break;
            }

            if (activeSubRoutine != null)
            {
                StopCoroutine(activeSubRoutine);
                activeSubRoutine = null;
            }

            IsMoving = true;
            Vector3 startPos = transform.localPosition;
            Vector3 upNormal = boardManager.GetLocalSurfaceNormal();
            Vector2 cellSize = boardManager.GetCellSizeLocal();
            float minCell = Mathf.Min(cellSize.x, cellSize.y);

            Vector3 travelDir = targetLocalPos - startPos;
            Vector3 sideAxis = Vector3.Cross(upNormal, travelDir);
            if (sideAxis.sqrMagnitude < 0.0001f)
            {
                sideAxis = Vector3.right;
            }
            sideAxis.Normalize();

            RotateTowardLocal(travelDir, upNormal);

            float elapsed = 0f;
            while (elapsed < linkMoveDuration)
            {
                elapsed += Time.deltaTime;
                float t = Mathf.Clamp01(elapsed / linkMoveDuration);
                float eased = Mathf.SmoothStep(0f, 1f, t);

                Vector3 pos = Vector3.Lerp(startPos, targetLocalPos, eased);
                if (linkType == BoardLinkType.Ladder)
                {
                    // Sedikit terangkat saat memanjat tangga agar terlihat jelas di atas papan.
                    pos += upNormal * (Mathf.Sin(t * Mathf.PI) * minCell * 0.45f);
                }
                else if (linkType == BoardLinkType.Snake)
                {
                    // Liukan halus menyerupai tubuh ular saat turun ke ekor.
                    float wiggle = Mathf.Sin(t * Mathf.PI * 4f) * Mathf.Sin(t * Mathf.PI) * minCell * snakeWiggleRatio;
                    pos += sideAxis * wiggle + upNormal * (Mathf.Sin(t * Mathf.PI) * minCell * 0.25f);
                }

                transform.localPosition = pos;
                yield return null;
            }

            transform.localPosition = targetLocalPos;
            CurrentTile = targetTile;
            IsMoving = false;
        }

        /// <summary>
        /// Menghentikan coroutine internal perpindahan pion bila permainan di-reset.
        /// </summary>
        public void StopMovement()
        {
            if (activeSubRoutine != null)
            {
                StopCoroutine(activeSubRoutine);
                activeSubRoutine = null;
            }

            IsMoving = false;
        }

        private void ApplyColor(Color color)
        {
            if (visualRenderer == null)
            {
                visualRenderer = GetComponentInChildren<Renderer>();
            }

            if (visualRenderer == null)
            {
                return;
            }

            propertyBlock ??= new MaterialPropertyBlock();
            visualRenderer.GetPropertyBlock(propertyBlock);
            propertyBlock.SetColor(BaseColorId, color);
            propertyBlock.SetColor(ColorId, color);
            visualRenderer.SetPropertyBlock(propertyBlock);
        }

        private void RotateTowardLocal(Vector3 localDelta, Vector3 upNormal)
        {
            Vector3 planar = Vector3.ProjectOnPlane(localDelta, upNormal);
            if (planar.sqrMagnitude > 0.00001f)
            {
                transform.localRotation = Quaternion.LookRotation(planar.normalized, upNormal);
            }
        }

        private IEnumerator SmoothShiftRoutine(Vector3 targetLocal, float duration)
        {
            Vector3 start = transform.localPosition;
            float elapsed = 0f;
            float safeDuration = Mathf.Max(0.01f, duration);

            while (elapsed < safeDuration)
            {
                elapsed += Time.deltaTime;
                transform.localPosition = Vector3.Lerp(start, targetLocal, Mathf.Clamp01(elapsed / safeDuration));
                yield return null;
            }

            transform.localPosition = targetLocal;
            activeSubRoutine = null;
        }
    }
}
