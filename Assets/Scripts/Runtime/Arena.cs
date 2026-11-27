using SensFinder.Core;
using UnityEngine;

namespace SensFinder
{
    /// <summary>Builds the range procedurally (no scene assets needed) and draws the target.</summary>
    public sealed class Arena
    {
        const float TargetDistance = 20f;
        /// <summary>Assets/Resources/SensFinderLit.mat, created by the build script so the shader ships in builds.</summary>
        public const string MaterialResource = "SensFinderLit";
        static Material template;
        static readonly Color TargetColor = new Color(1f, 0.25f, 0.3f);
        static readonly Color TrackOnColor = new Color(0.3f, 1f, 0.45f);

        readonly Transform targetTf;
        readonly Renderer targetRenderer;
        readonly Transform cameraTf;

        public Arena(Transform cameraTransform)
        {
            cameraTf = cameraTransform;
            template = Resources.Load<Material>(MaterialResource);
            if (template == null)
                Debug.LogWarning("SensFinder: Resources/" + MaterialResource + " missing; using default materials (pink in builds). Run SensFinder > Create Arena Material.");
            var root = new GameObject("Arena").transform;
            var grid = MakeGridTexture();

            // floor, ceiling and walls far enough away that targets float in front of them
            MakeBlock(root, "Floor", new Vector3(0, -6, 0), new Vector3(120, 1, 120), new Color(0.32f, 0.34f, 0.38f), grid, 30);
            MakeBlock(root, "Ceiling", new Vector3(0, 30, 0), new Vector3(120, 1, 120), new Color(0.22f, 0.23f, 0.26f), grid, 30);
            MakeBlock(root, "WallN", new Vector3(0, 12, 60), new Vector3(120, 40, 1), new Color(0.40f, 0.42f, 0.47f), grid, 30);
            MakeBlock(root, "WallS", new Vector3(0, 12, -60), new Vector3(120, 40, 1), new Color(0.40f, 0.42f, 0.47f), grid, 30);
            MakeBlock(root, "WallE", new Vector3(60, 12, 0), new Vector3(1, 40, 120), new Color(0.37f, 0.39f, 0.44f), grid, 30);
            MakeBlock(root, "WallW", new Vector3(-60, 12, 0), new Vector3(1, 40, 120), new Color(0.37f, 0.39f, 0.44f), grid, 30);

            // a marker straight ahead (yaw 0) for the 360 check
            MakeBlock(root, "Marker", new Vector3(0, 6, 45), new Vector3(0.6f, 24, 0.6f), new Color(1f, 0.8f, 0.2f), null, 1);

            var target = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            target.name = "Target";
            Object.Destroy(target.GetComponent<Collider>());
            targetTf = target.transform;
            targetRenderer = target.GetComponent<Renderer>();
            ApplyTemplate(targetRenderer);
            targetRenderer.material.color = TargetColor;
            target.SetActive(false);

            if (Object.FindAnyObjectByType<Light>() == null)
            {
                var light = new GameObject("Sun").AddComponent<Light>();
                light.type = LightType.Directional;
                light.transform.rotation = Quaternion.Euler(50, -30, 0);
                light.intensity = 1.1f;
            }
            RenderSettings.ambientLight = new Color(0.45f, 0.45f, 0.5f);
        }

        public void ShowTarget(TargetState state, bool trackingOnTarget)
        {
            if (!state.Visible)
            {
                targetTf.gameObject.SetActive(false);
                return;
            }
            double x, y, z;
            AngleMath.Direction(state.Position, out x, out y, out z);
            targetTf.position = cameraTf.position + new Vector3((float)x, (float)y, (float)z) * TargetDistance;
            float worldRadius = TargetDistance * Mathf.Sin((float)(state.Radius * Mathf.Deg2Rad));
            targetTf.localScale = Vector3.one * worldRadius * 2f;
            targetRenderer.material.color = trackingOnTarget ? TrackOnColor : TargetColor;
            targetTf.gameObject.SetActive(true);
        }

        public void HideTarget()
        {
            targetTf.gameObject.SetActive(false);
        }

        static void MakeBlock(Transform parent, string name, Vector3 pos, Vector3 scale, Color color, Texture2D tex, float tiles)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.position = pos;
            go.transform.localScale = scale;
            Object.Destroy(go.GetComponent<Collider>());
            var renderer = go.GetComponent<Renderer>();
            ApplyTemplate(renderer);
            var mat = renderer.material;
            mat.color = color;
            if (tex != null)
            {
                mat.mainTexture = tex;
                mat.mainTextureScale = new Vector2(tiles, tiles);
            }
        }

        static void ApplyTemplate(Renderer r)
        {
            if (template != null) r.sharedMaterial = new Material(template);
        }

        static Texture2D MakeGridTexture()
        {
            const int size = 64;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, true);
            var px = new Color32[size * size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    bool line = x < 2 || y < 2;
                    byte v = line ? (byte)150 : (byte)235;
                    px[y * size + x] = new Color32(v, v, v, 255);
                }
            tex.SetPixels32(px);
            tex.Apply(true);
            tex.wrapMode = TextureWrapMode.Repeat;
            tex.filterMode = FilterMode.Trilinear;
            tex.anisoLevel = 8;
            return tex;
        }
    }
}
