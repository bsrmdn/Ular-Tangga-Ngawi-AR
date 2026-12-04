using ARNgawi.Gameplay;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace ARNgawi.Editor
{
    /// <summary>
    /// Utilitas Editor untuk membuat aset RenderTexture, PhysicsMaterial, Material & Prefab dadu 3D,
    /// serta rig DicePhysicsStage di Scene aktif tanpa menyentuh file .unity secara langsung.
    /// </summary>
    public static class NgawiDiceAssetUtility
    {
        private const string RenderTexturesFolder = "Assets/_Project/RenderTextures";
        private const string PhysicsFolder = "Assets/_Project/Physics";
        private const string MaterialsFolder = "Assets/_Project/Materials";
        private const string PrefabsFolder = "Assets/_Project/Prefabs";

        private const string DiceRenderTexturePath = RenderTexturesFolder + "/DiceRenderTexture.renderTexture";
        private const string DicePhysicsMatPath = PhysicsFolder + "/PM_DiceLowBounce.physicsMaterial";
        private const string DiceBodyMatPath = MaterialsFolder + "/Mat_DiceBody.mat";
        private const string DicePipMatPath = MaterialsFolder + "/Mat_DicePip.mat";
        private const string DicePrefabPath = PrefabsFolder + "/Dice_Ngawi.prefab";

        private const string DiceLayerName = "DiceStage";

        /// <summary>
        /// Membuat RenderTexture (512x512), PhysicsMaterial pantulan rendah, Material dadu URP, dan Prefab Dice_Ngawi.
        /// </summary>
        [MenuItem("Tools/AR Ngawi/4. Buat Aset Dadu (RenderTexture, Material & Prefab Dadu)", priority = 4)]
        public static void CreateDefaultDiceAssets()
        {
            EnsureFolderHierarchy(RenderTexturesFolder);
            EnsureFolderHierarchy(PhysicsFolder);
            EnsureFolderHierarchy(MaterialsFolder);
            EnsureFolderHierarchy(PrefabsFolder);

            RenderTexture rt = CreateOrLoadRenderTexture();
            PhysicsMaterial physMat = CreateOrLoadPhysicsMaterial();
            Material bodyMat = CreateOrLoadMaterial(DiceBodyMatPath, new Color(0.97f, 0.96f, 0.92f, 1f), 0.35f);
            Material pipMat = CreateOrLoadMaterial(DicePipMatPath, new Color(0.12f, 0.12f, 0.14f, 1f), 0.25f);
            GameObject dicePrefab = CreateOrLoadDicePrefab(physMat, bodyMat, pipMat);

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            if (dicePrefab != null)
            {
                EditorGUIUtility.PingObject(dicePrefab);
                Selection.activeObject = dicePrefab;
            }
            else if (rt != null)
            {
                EditorGUIUtility.PingObject(rt);
            }

            Debug.Log($"[AR Ngawi Dice Setup] Aset dadu siap: '{DiceRenderTexturePath}', '{DicePhysicsMatPath}', dan '{DicePrefabPath}'.");
        }

        /// <summary>
        /// Membuat GameObject DicePhysicsStage di posisi (0, -100, 0) lengkap dengan kamera URP,
        /// lampu stage, kotak pembatas tertutup, dan instance dadu.
        /// </summary>
        [MenuItem("Tools/AR Ngawi/5. Buat Rig DicePhysicsStage di Scene Aktif", priority = 5)]
        public static void CreateDicePhysicsStageInScene()
        {
            CreateDefaultDiceAssets();

            RenderTexture rt = AssetDatabase.LoadAssetAtPath<RenderTexture>(DiceRenderTexturePath);
            PhysicsMaterial physMat = AssetDatabase.LoadAssetAtPath<PhysicsMaterial>(DicePhysicsMatPath);
            GameObject dicePrefab = AssetDatabase.LoadAssetAtPath<GameObject>(DicePrefabPath);

            GameObject stageRoot = new GameObject("DicePhysicsStage");
            Undo.RegisterCreatedObjectUndo(stageRoot, "Buat Rig DicePhysicsStage");
            stageRoot.transform.position = new Vector3(0f, -100f, 0f);

            DicePhysicsStage stage = stageRoot.AddComponent<DicePhysicsStage>();

            // Instance Dadu
            GameObject diceInstance = dicePrefab != null
                ? (GameObject)PrefabUtility.InstantiatePrefab(dicePrefab, stageRoot.transform)
                : GameObject.CreatePrimitive(PrimitiveType.Cube);

            diceInstance.name = "Dice_Ngawi";
            diceInstance.transform.SetParent(stageRoot.transform, false);
            diceInstance.transform.localPosition = new Vector3(0f, 0.35f, 0f);

            Rigidbody diceRb = diceInstance.GetComponent<Rigidbody>();
            if (diceRb == null)
            {
                diceRb = diceInstance.AddComponent<Rigidbody>();
                diceRb.collisionDetectionMode = CollisionDetectionMode.Continuous;
                diceRb.interpolation = RigidbodyInterpolation.Interpolate;
            }

            Collider diceCol = diceInstance.GetComponent<Collider>();

            // Kamera Sekunder URP
            GameObject camGo = new GameObject("DiceStageCamera");
            camGo.transform.SetParent(stageRoot.transform, false);
            camGo.transform.localPosition = new Vector3(0f, 1.15f, -0.35f);
            camGo.transform.LookAt(stageRoot.transform.position + new Vector3(0f, 0.12f, 0f), Vector3.up);

            Camera cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.08f, 0.11f, 0.18f, 1f);
            cam.fieldOfView = 46f;
            cam.nearClipPlane = 0.1f;
            cam.farClipPlane = 10f;
            cam.allowMSAA = false;
            cam.allowHDR = false;
            cam.targetTexture = rt;

            int diceLayer = LayerMask.NameToLayer(DiceLayerName);
            if (diceLayer >= 0)
            {
                cam.cullingMask = 1 << diceLayer;
                SetLayerRecursive(stageRoot, diceLayer);
            }
            else
            {
                Debug.LogWarning($"[AR Ngawi Dice Setup] Layer '{DiceLayerName}' belum ada di Project Settings > Tags and Layers. Buat layer tersebut agar kamera dadu terisolasi penuh.");
            }

            UniversalAdditionalCameraData urpCam = camGo.AddComponent<UniversalAdditionalCameraData>();
            urpCam.renderType = CameraRenderType.Base;
            urpCam.allowXRRendering = false;
            urpCam.allowHDROutput = false;

            // Cahaya khusus stage dadu (agar tidak gelap di koordinat terpisah)
            GameObject lightGo = new GameObject("DiceStageLight");
            lightGo.transform.SetParent(stageRoot.transform, false);
            lightGo.transform.localPosition = new Vector3(0.4f, 1.4f, -0.4f);
            Light pointLight = lightGo.AddComponent<Light>();
            pointLight.type = LightType.Point;
            pointLight.range = 5f;
            pointLight.intensity = 2.5f;
            pointLight.color = Color.white;

            // Wire serialized fields ke DicePhysicsStage & bangun enclosure
            SerializedObject serializedStage = new SerializedObject(stage);
            serializedStage.FindProperty("diceRigidbody").objectReferenceValue = diceRb;
            serializedStage.FindProperty("diceCollider").objectReferenceValue = diceCol;
            serializedStage.FindProperty("diceCamera").objectReferenceValue = cam;
            serializedStage.FindProperty("targetRenderTexture").objectReferenceValue = rt;
            serializedStage.FindProperty("lowBouncePhysicsMaterial").objectReferenceValue = physMat;
            serializedStage.ApplyModifiedPropertiesWithoutUndo();

            stage.EnsureEnclosureColliders();

            Selection.activeGameObject = stageRoot;
            Debug.Log("[AR Ngawi Dice Setup] Rig 'DicePhysicsStage' berhasil dibuat di (0, -100, 0). Sambungkan ke UIDiceController dan arahkan RawImage ke DiceRenderTexture.");
        }

        private static RenderTexture CreateOrLoadRenderTexture()
        {
            RenderTexture existing = AssetDatabase.LoadAssetAtPath<RenderTexture>(DiceRenderTexturePath);
            if (existing != null)
            {
                return existing;
            }

            var rt = new RenderTexture(512, 512, 24, RenderTextureFormat.ARGB32)
            {
                name = "DiceRenderTexture",
                antiAliasing = 1,
                useMipMap = false,
                autoGenerateMips = false
            };
            rt.Create();

            AssetDatabase.CreateAsset(rt, DiceRenderTexturePath);
            EditorUtility.SetDirty(rt);
            return rt;
        }

        private static PhysicsMaterial CreateOrLoadPhysicsMaterial()
        {
            PhysicsMaterial existing = AssetDatabase.LoadAssetAtPath<PhysicsMaterial>(DicePhysicsMatPath);
            if (existing != null)
            {
                return existing;
            }

            var mat = new PhysicsMaterial("PM_DiceLowBounce")
            {
                bounciness = 0.25f,
                dynamicFriction = 0.5f,
                staticFriction = 0.55f,
                bounceCombine = PhysicsMaterialCombine.Minimum,
                frictionCombine = PhysicsMaterialCombine.Average
            };

            AssetDatabase.CreateAsset(mat, DicePhysicsMatPath);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static Material CreateOrLoadMaterial(string assetPath, Color color, float smoothness)
        {
            Material existing = AssetDatabase.LoadAssetAtPath<Material>(assetPath);
            if (existing != null)
            {
                return existing;
            }

            Shader shader = Shader.Find("Universal Render Pipeline/Lit")
                ?? Shader.Find("Universal Render Pipeline/Simple Lit")
                ?? Shader.Find("Standard");

            if (shader == null)
            {
                return null;
            }

            var mat = new Material(shader);
            if (mat.HasProperty("_BaseColor"))
            {
                mat.SetColor("_BaseColor", color);
            }
            if (mat.HasProperty("_Color"))
            {
                mat.SetColor("_Color", color);
            }
            if (mat.HasProperty("_Smoothness"))
            {
                mat.SetFloat("_Smoothness", smoothness);
            }

            AssetDatabase.CreateAsset(mat, assetPath);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static GameObject CreateOrLoadDicePrefab(PhysicsMaterial physMat, Material bodyMat, Material pipMat)
        {
            GameObject existing = AssetDatabase.LoadAssetAtPath<GameObject>(DicePrefabPath);
            if (existing != null)
            {
                return existing;
            }

            GameObject dice = GameObject.CreatePrimitive(PrimitiveType.Cube);
            dice.name = "Dice_Ngawi";
            dice.transform.localScale = new Vector3(0.22f, 0.22f, 0.22f);

            if (dice.TryGetComponent(out BoxCollider box))
            {
                box.sharedMaterial = physMat;
            }

            if (bodyMat != null && dice.TryGetComponent(out MeshRenderer bodyRenderer))
            {
                bodyRenderer.sharedMaterial = bodyMat;
            }

            Rigidbody rb = dice.AddComponent<Rigidbody>();
            rb.mass = 1f;
            rb.linearDamping = 0.2f;
            rb.angularDamping = 0.35f;
            rb.collisionDetectionMode = CollisionDetectionMode.Continuous;
            rb.interpolation = RigidbodyInterpolation.Interpolate;

            // Pemetaan pip visual agar tepat sesuai pemetaan default DicePhysicsStage (+Y=1, -Y=6, +Z=2, -Z=5, +X=3, -X=4)
            AddFacePips(dice.transform, Vector3.up, Vector3.right, Vector3.forward, 1, pipMat);
            AddFacePips(dice.transform, Vector3.down, Vector3.right, Vector3.back, 6, pipMat);
            AddFacePips(dice.transform, Vector3.forward, Vector3.left, Vector3.up, 2, pipMat);
            AddFacePips(dice.transform, Vector3.back, Vector3.right, Vector3.up, 5, pipMat);
            AddFacePips(dice.transform, Vector3.right, Vector3.forward, Vector3.up, 3, pipMat);
            AddFacePips(dice.transform, Vector3.left, Vector3.back, Vector3.up, 4, pipMat);

            GameObject prefab = PrefabUtility.SaveAsPrefabAsset(dice, DicePrefabPath);
            Object.DestroyImmediate(dice);
            return prefab;
        }

        private static void AddFacePips(Transform diceParent, Vector3 faceNormal, Vector3 rightAxis, Vector3 upAxis, int value, Material pipMat)
        {
            const float faceSurface = 0.502f;
            const float offset = 0.24f;
            Vector3 pipScale = new Vector3(0.14f, 0.14f, 0.04f);

            Vector2[] coords = value switch
            {
                1 => new[] { Vector2.zero },
                2 => new[] { new Vector2(-offset, offset), new Vector2(offset, -offset) },
                3 => new[] { new Vector2(-offset, offset), Vector2.zero, new Vector2(offset, -offset) },
                4 => new[] { new Vector2(-offset, offset), new Vector2(offset, offset), new Vector2(-offset, -offset), new Vector2(offset, -offset) },
                5 => new[] { new Vector2(-offset, offset), new Vector2(offset, offset), Vector2.zero, new Vector2(-offset, -offset), new Vector2(offset, -offset) },
                6 => new[]
                {
                    new Vector2(-offset, offset), new Vector2(offset, offset),
                    new Vector2(-offset, 0f), new Vector2(offset, 0f),
                    new Vector2(-offset, -offset), new Vector2(offset, -offset)
                },
                _ => new[] { Vector2.zero }
            };

            for (int i = 0; i < coords.Length; i++)
            {
                GameObject pip = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                pip.name = $"Pip_{value}_{i + 1}";
                pip.transform.SetParent(diceParent, false);
                pip.transform.localPosition = faceNormal * faceSurface + rightAxis * coords[i].x + upAxis * coords[i].y;
                pip.transform.localRotation = Quaternion.LookRotation(faceNormal, upAxis);
                pip.transform.localScale = pipScale;

                if (pip.TryGetComponent(out Collider pipCollider))
                {
                    Object.DestroyImmediate(pipCollider);
                }

                if (pipMat != null && pip.TryGetComponent(out MeshRenderer pipRenderer))
                {
                    pipRenderer.sharedMaterial = pipMat;
                    pipRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                }
            }
        }

        private static void SetLayerRecursive(GameObject target, int layer)
        {
            target.layer = layer;
            foreach (Transform child in target.transform)
            {
                SetLayerRecursive(child.gameObject, layer);
            }
        }

        private static void EnsureFolderHierarchy(string fullAssetPath)
        {
            if (AssetDatabase.IsValidFolder(fullAssetPath))
            {
                return;
            }

            string[] parts = fullAssetPath.Split('/');
            string current = parts[0];
            for (int i = 1; i < parts.Length; i++)
            {
                string next = current + "/" + parts[i];
                if (!AssetDatabase.IsValidFolder(next))
                {
                    AssetDatabase.CreateFolder(current, parts[i]);
                }

                current = next;
            }
        }
    }
}
