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
            camera.backgroundColor = Color.black;

            var proxy = GameObject.CreatePrimitive(PrimitiveType.Quad);
            proxy.name = "Planet Ray Proxy";
            if (Application.isPlaying) Object.Destroy(proxy.GetComponent<Collider>());
            else Object.DestroyImmediate(proxy.GetComponent<Collider>());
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
        public double AltitudeMeters => altitude * (PlanetDetail.EarthRadiusMeters / PlanetRadius);

        const float MinAltitude = 18f / 1e7f;
        const float MaxAltitude = 1e17f;
        const float DegreesPerPixel = 0.22f;
        const float WheelExponent = 0.18f;

        // Same initial view as latitude 20°, longitude -35°; no geographic up lock.
        Quaternion orbitRotation = Quaternion.Euler(20f, -55f, 0f);
        Quaternion publishedOrbitRotation;
        double orbitX, orbitY, orbitZ, orbitW = 1.0;
        bool doubleRotationInitialized;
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
            SyncDoubleRotation();
            float sensitivity = DegreesPerPixel * Mathf.Min(altitude / 18f, 50f);
            double halfRadiansPerPixel = sensitivity * (System.Math.PI / 360.0);
            double yaw = delta.x * halfRadiansPerPixel;
            double pitch = -delta.y * halfRadiansPerPixel;
            // Right multiplication rotates in the current camera frame: yaw, then pitch.
            // Sin retains tiny rotations even when Cos rounds to one.
            MultiplyOrbit(0.0, System.Math.Sin(yaw), 0.0, System.Math.Cos(yaw));
            MultiplyOrbit(System.Math.Sin(pitch), 0.0, 0.0, System.Math.Cos(pitch));
            NormalizeDoubleRotation();
            PublishOrbitRotation();
        }

        void MultiplyOrbit(double x, double y, double z, double w)
        {
            double nextX = orbitW * x + orbitX * w + orbitY * z - orbitZ * y;
            double nextY = orbitW * y - orbitX * z + orbitY * w + orbitZ * x;
            double nextZ = orbitW * z + orbitX * y - orbitY * x + orbitZ * w;
            double nextW = orbitW * w - orbitX * x - orbitY * y - orbitZ * z;
            orbitX = nextX;
            orbitY = nextY;
            orbitZ = nextZ;
            orbitW = nextW;
        }

        void NormalizeDoubleRotation()
        {
            double length = System.Math.Sqrt(orbitX * orbitX + orbitY * orbitY
                + orbitZ * orbitZ + orbitW * orbitW);
            if (length == 0.0)
            {
                orbitX = orbitY = orbitZ = 0.0;
                orbitW = 1.0;
                return;
            }
            orbitX /= length;
            orbitY /= length;
            orbitZ /= length;
            orbitW /= length;
        }

        void SyncDoubleRotation()
        {
            // Compare components exactly: Unity's Quaternion == ignores small changes.
            // Our own float publication must never replace the accumulated double state.
            if (doubleRotationInitialized
                && orbitRotation.x == publishedOrbitRotation.x
                && orbitRotation.y == publishedOrbitRotation.y
                && orbitRotation.z == publishedOrbitRotation.z
                && orbitRotation.w == publishedOrbitRotation.w) return;

            orbitX = orbitRotation.x;
            orbitY = orbitRotation.y;
            orbitZ = orbitRotation.z;
            orbitW = orbitRotation.w;
            NormalizeDoubleRotation();
            doubleRotationInitialized = true;
            PublishOrbitRotation();
        }

        void PublishOrbitRotation()
        {
            orbitRotation = new Quaternion((float)orbitX, (float)orbitY,
                (float)orbitZ, (float)orbitW).normalized;
            publishedOrbitRotation = orbitRotation;
        }

        public void GetFrame(out double rx, out double ry, out double rz,
            out double ux, out double uy, out double uz,
            out double fx, out double fy, out double fz)
        {
            SyncDoubleRotation();
            rx = 1.0 - 2.0 * (orbitY * orbitY + orbitZ * orbitZ);
            ry = 2.0 * (orbitX * orbitY + orbitZ * orbitW);
            rz = 2.0 * (orbitX * orbitZ - orbitY * orbitW);
            ux = 2.0 * (orbitX * orbitY - orbitZ * orbitW);
            uy = 1.0 - 2.0 * (orbitX * orbitX + orbitZ * orbitZ);
            uz = 2.0 * (orbitY * orbitZ + orbitX * orbitW);
            fx = 2.0 * (orbitX * orbitZ + orbitY * orbitW);
            fy = 2.0 * (orbitY * orbitZ - orbitX * orbitW);
            fz = 1.0 - 2.0 * (orbitX * orbitX + orbitY * orbitY);
        }

        void UpdateCamera()
        {
            GetFrame(out double rx, out double ry, out double rz,
                out double ux, out double uy, out double uz,
                out double fx, out double fy, out double fz);
            // The transform is only a float proxy; rendering uses the double frame below.
            double distance = (double)PlanetRadius + altitude;
            transform.SetPositionAndRotation(new Vector3((float)(-fx * distance),
                (float)(-fy * distance), (float)(-fz * distance)), orbitRotation);

            if (viewCamera == null || proxy == null) return;
            viewCamera.nearClipPlane = Mathf.Max(0.000001f, Mathf.Min(0.02f, altitude * 0.1f));
            viewCamera.farClipPlane = Mathf.Max(1000f, Mathf.Min(MaxAltitude, PlanetRadius + altitude + 100f));

            float tanHalfFov = Mathf.Tan(viewCamera.fieldOfView * 0.5f * Mathf.Deg2Rad);
            float proxyDistance = 1f;
            proxy.localPosition = Vector3.forward * proxyDistance;
            proxy.localScale = new Vector3(2f * proxyDistance * tanHalfFov * viewCamera.aspect,
                2f * proxyDistance * tanHalfFov, 1f);

            Shader.SetGlobalFloat("_PlanetAltitude", altitude);
            Shader.SetGlobalFloat("_PlanetAltitudeMeters", altitude * (float)(PlanetDetail.EarthRadiusMeters / PlanetRadius));
            Shader.SetGlobalFloat("_PlanetTanHalfFov", tanHalfFov);
            Shader.SetGlobalFloat("_PlanetAspect", viewCamera.aspect);
            Shader.SetGlobalVector("_PlanetCameraRight", new Vector3((float)rx, (float)ry, (float)rz));
            Shader.SetGlobalVector("_PlanetCameraUp", new Vector3((float)ux, (float)uy, (float)uz));
            Shader.SetGlobalVector("_PlanetCameraForward", new Vector3((float)fx, (float)fy, (float)fz));
            Shader.SetGlobalVector("_PlanetCameraForwardLo", new Vector3(
                (float)(fx - (double)(float)fx), (float)(fy - (double)(float)fy),
                (float)(fz - (double)(float)fz)));
            Shader.SetGlobalVector("_PlanetCameraRightLo", new Vector3(
                (float)(rx - (double)(float)rx), (float)(ry - (double)(float)ry),
                (float)(rz - (double)(float)rz)));
            Shader.SetGlobalVector("_PlanetCameraUpLo", new Vector3(
                (float)(ux - (double)(float)ux), (float)(uy - (double)(float)uy),
                (float)(uz - (double)(float)uz)));
            Shader.SetGlobalVector("_PlanetCameraForwardLo", new Vector3(
                (float)(fx - (double)(float)fx), (float)(fy - (double)(float)fy),
                (float)(fz - (double)(float)fz)));
            if (sun != null)
            {
                var light = sun.GetComponent<Light>();
                Shader.SetGlobalVector("_PlanetLightDirection", -sun.forward);
                Color direct = light != null && light.enabled ? light.color * light.intensity : Color.black;
                Shader.SetGlobalColor("_PlanetSunColor", direct);
            }
            Shader.SetGlobalFloat("_PlanetAmbientLight", 0.08f);
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        void OnGUI()
        {
            GUILayout.BeginArea(new Rect(12f, 12f, 380f, 76f), GUI.skin.box);
            GUILayout.Label("Finity | Spherical orbit preview");
            GUILayout.Label($"Altitude: {AltitudeMeters:N1} m | Left-drag: orbit | Wheel: exponential zoom");
            GUILayout.Label(SphericalRoadNetwork.Status);
            GUILayout.EndArea();
        }
    }
}
