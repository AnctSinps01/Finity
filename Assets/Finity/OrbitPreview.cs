using UnityEngine;

namespace FinityDemo
{
    static class OrbitPreviewBootstrap
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void CreatePreview()
        {
            if (Object.FindAnyObjectByType<OrbitPreviewController>() != null) return;

            var root = new GameObject("Finity Orbit Preview");
            var shader = Shader.Find("Finity/AnalyticPlanet");
            if (shader == null)
            {
                Debug.LogError("Finity/AnalyticPlanet shader is missing.");
                return;
            }
            var material = new Material(shader)
            {
                name = "Analytic Planet Material",
                hideFlags = HideFlags.DontSave
            };
            material.SetFloat("_PlanetRadius", OrbitPreviewController.PlanetRadius);

            var cameraObject = new GameObject("Orbit Camera");
            cameraObject.tag = "MainCamera";
            var camera = cameraObject.AddComponent<Camera>();
            camera.nearClipPlane = 0.02f;
            camera.farClipPlane = 1000000f;
            camera.fieldOfView = 60f;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = Color.white;

            var proxy = GameObject.CreatePrimitive(PrimitiveType.Quad);
            proxy.name = "Planet Ray Proxy";
            Object.Destroy(proxy.GetComponent<Collider>());
            proxy.GetComponent<Renderer>().sharedMaterial = material;
            proxy.GetComponent<Renderer>().enabled = false; // Enabled after all GPU buffers are bound.
            proxy.transform.SetParent(cameraObject.transform, false);

            var sunObject = new GameObject("Preview Sun");
            sunObject.transform.SetParent(root.transform, false);
            sunObject.transform.rotation = Quaternion.Euler(35f, -30f, 0f);
            var sun = sunObject.AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.intensity = 1.2f;
            sun.color = new Color(1f, 0.96f, 0.88f);
            sun.shadows = LightShadows.Soft;

            cameraObject.AddComponent<OrbitPreviewController>();
            root.AddComponent<SphericalRoadNetwork>();

            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.32f, 0.35f, 0.39f);
        }
    }

    sealed class OrbitPreviewController : MonoBehaviour
    {
        public const float PlanetRadius = 10f;
        public static OrbitPreviewController Instance { get; private set; }
        public float Altitude => altitude;

        const float MinAltitude = 0.00001f;
        const float MaxAltitude = 1e17f;
        const float DegreesPerPixel = 0.22f;
        const float WheelExponent = 0.18f;

        // Same initial view as latitude 20°, longitude -35°; no geographic up lock.
        Quaternion orbitRotation = Quaternion.Euler(20f, -55f, 0f);
        float altitude = 18f;
        Vector3 previousMouse;
        bool dragging;
        Camera viewCamera;
        Transform proxy;
        Transform sun;

        void Awake()
        {
            Instance = this;
            viewCamera = GetComponent<Camera>();
            proxy = transform.Find("Planet Ray Proxy");
            sun = GameObject.Find("Preview Sun")?.transform;
            UpdateCamera();
        }

        void Update()
        {
            if (Input.GetMouseButtonDown(0))
            {
                previousMouse = Input.mousePosition;
                dragging = true;
            }
            if (Input.GetMouseButtonUp(0)) dragging = false;

            if (dragging && Input.GetMouseButton(0))
            {
                Vector3 mouse = Input.mousePosition;
                Vector3 delta = mouse - previousMouse;
                previousMouse = mouse;
                ApplyOrbitDrag(new Vector2(delta.x, delta.y));
            }

            float wheel = Input.mouseScrollDelta.y;
            if (Mathf.Abs(wheel) > 0.001f)
                altitude = Mathf.Clamp(altitude * Mathf.Exp(-wheel * WheelExponent), MinAltitude, MaxAltitude);

            UpdateCamera();
        }

        void ApplyOrbitDrag(Vector2 delta)
        {
            float sensitivity = DegreesPerPixel * Mathf.Min(altitude / 18f, 50f);
            Quaternion yaw = Quaternion.AngleAxis(delta.x * sensitivity, Vector3.up);
            Quaternion pitch = Quaternion.AngleAxis(-delta.y * sensitivity, Vector3.right);
            // Right multiplication rotates in the current camera frame.
            // Normalize to avoid drift after long sequences of small drags.
            orbitRotation = (orbitRotation * yaw * pitch).normalized;
        }

        void UpdateCamera()
        {
            Vector3 radial = orbitRotation * Vector3.back;
            transform.SetPositionAndRotation(radial * (PlanetRadius + altitude), orbitRotation);

            if (viewCamera == null || proxy == null) return;
            viewCamera.nearClipPlane = Mathf.Max(0.000001f, Mathf.Min(0.02f, altitude * 0.1f));
            viewCamera.farClipPlane = Mathf.Max(1000f, Mathf.Min(MaxAltitude, PlanetRadius + altitude + 100f));

            float tanHalfFov = Mathf.Tan(viewCamera.fieldOfView * 0.5f * Mathf.Deg2Rad);
            float proxyDistance = 1f;
            proxy.localPosition = Vector3.forward * proxyDistance;
            proxy.localScale = new Vector3(2f * proxyDistance * tanHalfFov * viewCamera.aspect,
                2f * proxyDistance * tanHalfFov, 1f);

            Shader.SetGlobalFloat("_PlanetAltitude", altitude);
            Shader.SetGlobalFloat("_PlanetTanHalfFov", tanHalfFov);
            Shader.SetGlobalFloat("_PlanetAspect", viewCamera.aspect);
            Shader.SetGlobalVector("_PlanetCameraRight", transform.right);
            Shader.SetGlobalVector("_PlanetCameraUp", transform.up);
            Shader.SetGlobalVector("_PlanetCameraForward", transform.forward);
            if (sun != null) Shader.SetGlobalVector("_PlanetLightDirection", -sun.forward);
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        void OnGUI()
        {
            GUILayout.BeginArea(new Rect(12f, 12f, 380f, 76f), GUI.skin.box);
            GUILayout.Label("Finity | Spherical orbit preview");
            GUILayout.Label($"Altitude: {altitude:F2} units | Left-drag: orbit | Wheel: exponential zoom");
            GUILayout.Label(SphericalRoadNetwork.Status);
            GUILayout.EndArea();
        }
    }
}
