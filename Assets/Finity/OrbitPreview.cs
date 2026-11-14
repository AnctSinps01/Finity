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

        const float MinAltitude = 0.1f;
        const float MaxAltitude = 1e17f;
        const float DegreesPerPixel = 0.22f;
        const float WheelExponent = 0.18f;

        float longitude = -35f;
        float latitude = 20f;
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
                float distanceFactor = Mathf.Clamp(altitude / 18f, 0.02f, 50f);
                float orbitSensitivity = DegreesPerPixel * distanceFactor;
                longitude -= delta.x * orbitSensitivity;
                latitude = Mathf.Clamp(latitude - delta.y * orbitSensitivity, -89f, 89f);
            }

            float wheel = Input.mouseScrollDelta.y;
            if (Mathf.Abs(wheel) > 0.001f)
                altitude = Mathf.Clamp(altitude * Mathf.Exp(-wheel * WheelExponent), MinAltitude, MaxAltitude);

            UpdateCamera();
        }

        void UpdateCamera()
        {
            float lat = latitude * Mathf.Deg2Rad;
            float lon = longitude * Mathf.Deg2Rad;
            Vector3 radial = new Vector3(Mathf.Cos(lat) * Mathf.Cos(lon), Mathf.Sin(lat), Mathf.Cos(lat) * Mathf.Sin(lon));
            transform.position = radial * (PlanetRadius + altitude);
            transform.LookAt(Vector3.zero, Vector3.up);

            if (viewCamera == null || proxy == null) return;
            viewCamera.farClipPlane = Mathf.Max(1000f, Mathf.Min(MaxAltitude, PlanetRadius + altitude + 100f));

            float tanHalfFov = Mathf.Tan(viewCamera.fieldOfView * 0.5f * Mathf.Deg2Rad);
            float proxyDistance = 1f;
            proxy.localPosition = Vector3.forward * proxyDistance;
            proxy.localScale = new Vector3(2f * proxyDistance * tanHalfFov * viewCamera.aspect,
                2f * proxyDistance * tanHalfFov, 1f);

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
