using System;
using UnityEngine;
using Object = UnityEngine.Object;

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

            var cameraObject = new GameObject("Orbit Camera");
            cameraObject.tag = "MainCamera";
            var camera = cameraObject.AddComponent<Camera>();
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

            var sky = new GameObject("Planet Light Frame");
            sky.transform.SetParent(root.transform, false);
            var sunObject = new GameObject("Preview Sun");
            sunObject.transform.SetParent(sky.transform, false);
            // Start the residential landing in daylight. This is a single
            // planet-fixed sun, independent of later travel or camera motion.
            sunObject.transform.rotation = Quaternion.Euler(-35f, 150f, 0f);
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

    public sealed partial class OrbitPreviewController : MonoBehaviour
    {
        const double InitialHeight = 1.8 * PlanetDetail.EarthRadiusMeters;
        const double MinHeight = InitialHeight / 1e7;
        const double MaxHeight = PlanetDetail.EarthRadiusMeters * 1e16;
        public static OrbitPreviewController Instance { get; private set; }
        public double AltitudeMeters { get; private set; } = InitialHeight;
        public PlanetSpace Space { get; private set; }
        public PlanetVector PositionMeters => Normal * (PlanetDetail.EarthRadiusMeters + AltitudeMeters);
        public PlanetVector Normal { get; private set; }
        public PlanetVector Right { get; private set; }
        public PlanetVector Up { get; private set; }
        public PlanetVector Forward { get; private set; }

        const float DegreesPerPixel = 0.22f;
        const float WheelExponent = 0.18f;
        const double MovementSpeedPerAltitude = 1.0;

        // Same initial view as latitude 20°, longitude -35°; no geographic up lock.
        Quaternion orbitRotation = Quaternion.Euler(20f, -55f, 0f);
        Quaternion publishedOrbitRotation;
        double orbitX, orbitY, orbitZ, orbitW = 1.0;
        bool doubleRotationInitialized;
        bool movementMode;
        bool initialView=true;
        public PlanetWalker Walker { get; private set; }
        PlanetVector radial, heading;
        double movementPitchDegrees = -90.0;
        bool movementLookPaused;
        CursorLockMode previousCursorLockState;
        bool previousCursorVisible;
        Vector3 previousMouse;
        Vector3 pressPosition;
        bool moved;
        public bool ToolsOpen { get; private set; }
        bool showDemos,lookWasPaused;
        public AtlasView Atlas { get; private set; }
        public bool Mapping => Atlas!=null && Atlas.Active;
        bool dragging;
        Camera viewCamera;
        Transform proxy;
        Light sun;
        PlanetAtmosphere atmosphere;
        CityHorizon horizon;
        public float HorizonRange => horizon?.Range ?? 0;
        public int HorizonGroups => horizon?.Groups ?? 0;
        public int HorizonRows => horizon?.Rows ?? 0;
        public int HorizonBuildings => horizon?.Buildings ?? 0;
        public int HorizonDecks => horizon?.Decks ?? 0;
        public int HorizonSpans => horizon?.Spans ?? 0;
#if UNITY_EDITOR
        public float RegionalRange=>horizon?.OuterRange ?? 0;
        public int ReadRegionalBlocks()=>horizon?.ReadRegionalCount() ?? 0;
        public int HorizonUploaded=>horizon?.Uploaded ?? 0;
        public int HorizonRevision=>horizon?.Revision ?? 0;
        public bool HorizonShadowReady=>horizon?.ShadowReady ?? false;
        public int ReadVisibleBlocks() => horizon?.ReadVisibleCount() ?? 0;
#endif
        PlanetVector lightFrameOrigin;

        void Awake()
        {
            Instance = this;
            viewCamera = GetComponent<Camera>();
            proxy = transform.Find("Planet Ray Proxy");
            sun = GameObject.Find("Preview Sun")?.GetComponent<Light>();
            UpdateCamera();
        }

        void Update()
        {
            if(initialView)
            {
                var world=SphericalRoadNetwork.Instance;
                if(world==null || !world.Administration.IsCompleted) return;
                initialView=false;
                if(!world.Administration.IsCompletedSuccessfully)
                {
                    Debug.LogError("City survey failed: "+world.Administration.Exception);
                    ToggleTools();
                }
                else if(!movementMode && Atlas==null) FlyCity(world.Administration.Result.Cities.Example(0));
                return;
            }
            AdvanceTools();
            if(Input.GetKeyDown(KeyCode.H) && !Mapping && !ToolsOpen) hideFlightPanel=!hideFlightPanel;
            if(Input.GetKeyDown(KeyCode.M) || (ToolsOpen && Input.GetKeyDown(KeyCode.Escape)))
            {
                ToggleTools();
                return;
            }
            if(ToolsOpen) return;
            if(Input.GetKeyDown(KeyCode.U))
            {
                if(content is PlayWorld live) live.ToggleUses();
                else Atlas?.ToggleModelUses();
            }
            if(Mapping && Input.GetKeyDown(KeyCode.F) && Atlas.Administration.IsCompletedSuccessfully)
            {
                FlyCity(Atlas.Selection);
                return;
            }
            if(Mapping && Input.GetKeyDown(KeyCode.C))
                SetAtlas(AtlasLayer.Zoning);
            else if(Mapping && Input.GetKeyDown(KeyCode.Escape))
            {
                if(Atlas.CityModel!=null) Atlas.CloseModel();
                else ToggleTools();
                return;
            }
            if (movementMode)
            {
                if (Input.GetKeyDown(KeyCode.Escape))
                    PauseMovementLook();
                else if (movementLookPaused && Input.GetMouseButtonDown(0) && !PointerOverControls())
                    ResumeMovementLook();

                if (!movementLookPaused)
                {
                    Vector2 mouseDelta = new Vector2(Input.GetAxisRaw("Mouse X"), Input.GetAxisRaw("Mouse Y")) * 10f;
                    ApplyMovementLook(mouseDelta);
                    Vector2 move = new Vector2(
                        (Input.GetKey(KeyCode.D) ? 1f : 0f) - (Input.GetKey(KeyCode.A) ? 1f : 0f),
                        (Input.GetKey(KeyCode.W) ? 1f : 0f) - (Input.GetKey(KeyCode.S) ? 1f : 0f));
                    if (move.sqrMagnitude > 1f) move.Normalize();
                    MoveOnSurface(move, Time.deltaTime);
                    if(Walker==null) FlyVertical();
                }
            }
            else
            {
                if (Input.GetMouseButtonDown(0) && !PointerOverControls())
                {
                    previousMouse = pressPosition = Input.mousePosition;
                    moved = !Mapping;
                    dragging = true;
                }
                if (Input.GetMouseButtonUp(0))
                {
                    if(dragging && !moved && Mapping && !PointerOverControls())
                        Atlas.Pick(viewCamera.ScreenToViewportPoint(Input.mousePosition));
                    dragging=false;
                }

                if (dragging && Input.GetMouseButton(0))
                {
                    Vector3 mouse = Input.mousePosition;
                    moved |= (mouse-pressPosition).sqrMagnitude>16;
                    Vector3 delta = mouse - previousMouse;
                    if(moved)
                    {
                        previousMouse = mouse;
                        ApplyOrbitDrag(new Vector2(delta.x, delta.y));
                    }
                }
            }

            ScrollZoom(Input.mouseScrollDelta.y);
            UpdateCamera();
        }

        double pendingWheel;
        void ScrollZoom(float wheel)
        {
            if(Walker!=null || (Atlas?.InRelief!=true && !(content is PlayWorld && movementMode)))
            {
                pendingWheel=0;
                Zoom(wheel);
                return;
            }
            if(wheel*pendingWheel<0) pendingWheel=0;
            pendingWheel+=wheel;
            if(Math.Abs(pendingWheel)<.001) return;
            double step=pendingWheel*(1-Math.Exp(-22*Math.Min(.05,Time.unscaledDeltaTime)));
            if(Math.Abs(step)<.002) step=pendingWheel;
            step=Math.Clamp(step,-.55,.55);
            pendingWheel-=step;
            Zoom((float)step);
        }

        public void Zoom(float wheel)
        {
            if(Walker!=null || Atlas?.Growth!=null || Atlas?.CityModel!=null || Mathf.Abs(wheel)<=.001f) return;
            double bed=LocalBed();
            double factor=Math.Exp(-wheel*WheelExponent);
            // Even a large scroll must populate the column before descending
            // through it. Apply any remaining zoom relative to the first roof.
            const double entry=CityStream.LoadAltitude;
            if(Atlas?.InRelief==true && wheel>0 && AltitudeMeters*factor<12000)
            {
                factor*=AltitudeMeters/12000;
                EnterCityFromRelief(Normal,12000);
                bed=LocalBed();
            }
            if(Flight==null && wheel>0 && AltitudeMeters*factor<entry &&
                content is PlayWorld && movementMode && AltitudeMeters>=entry)
            {
                factor*=AltitudeMeters/entry;
                SetAltitudeMeters(entry);
                bed=LocalBed();
            }
            if(Flight!=null)
            {
                double surface=ZoomFloor(bed);
                double remaining=Math.Max(MinHeight,AltitudeMeters-surface)*factor;
                double desired=surface+remaining;
                if(surface>bed && wheel>0) desired=Math.Min(AltitudeMeters,Math.Max(surface+3,desired));
                AltitudeMeters=FlightHeight(desired);
                return;
            }
            double h=Math.Max(MinHeight,AltitudeMeters-bed)*factor;
            double minimum=(content is PlayWorld && movementMode) ? 3 : Atlas?.Layer==AtlasLayer.Relief ? 12000 : Mapping ? 2000 : MinHeight;
            AltitudeMeters=bed+Math.Clamp(h,minimum,Mapping ? 6*PlanetDetail.EarthRadiusMeters : MaxHeight);
        }

        public void ToggleTools()
        {
            pendingWheel=0;
            dragging=false;
            if(Mapping) { ReturnFromAtlas(); return; }
            ToolsOpen=!ToolsOpen;
            if(ToolsOpen)
            {
                showDemos=false;
                lookWasPaused=movementLookPaused;
                if(movementMode) PauseMovementLook();
            }
            else if(movementMode && !lookWasPaused) ResumeMovementLook();
        }

        public void SetAtlas(AtlasLayer layer)
        {
            pendingWheel=0;
            dragging=false;
            if(layer!=AtlasLayer.Off)
            {
                if(!Mapping) RememberCity();
                ToolsOpen=false;
                if(movementMode) SetMovementMode(false);
                CloseScene();
                Atlas ??= new AtlasView(this,SphericalRoadNetwork.Instance,proxy.GetComponent<Renderer>().sharedMaterial);
                if(!Mapping)
                {
                    Atlas.Select(Normal);
                    if(AltitudeMeters<80000 || AltitudeMeters>6*PlanetDetail.EarthRadiusMeters)
                        AltitudeMeters=InitialHeight;
                }
            }
            Atlas?.Show(layer);
            UpdateCamera();
        }

        public void FocusAtlas(PlanetVector point,double height,PlanetVector? north=null)
        {
            var frame=new PlanetFrame(point,north ?? Up);
            var n=frame.Up;
            var u=frame.Forward;
            var r=frame.Right;
            SetDoubleRotationFromFrame(r.X,r.Y,r.Z,u.X,u.Y,u.Z,-n.X,-n.Y,-n.Z);
            SetAltitudeMeters(height);
        }

        public void SetAltitudeMeters(double meters)
        {
            if (double.IsNaN(meters) || double.IsInfinity(meters)) throw new ArgumentOutOfRangeException(nameof(meters));
            StopWalking();
            AltitudeMeters = Flight!=null ? FlightHeight(meters) : Math.Clamp(meters, MinHeight, MaxHeight);
            UpdateCamera();
        }

        void PauseMovementLook()
        {
            movementLookPaused = true;
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }

        void ResumeMovementLook()
        {
            ToolsOpen=false;
            movementLookPaused = false;
            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
        }

        public bool MovementMode => movementMode;

        SceneContent content;
        public BridgeStream Viaducts => content?.Roads;
        public CityStream Flight => (content as PlayWorld)?.City;
        public ParcelMassStream Masses => (content as PlayWorld)?.Masses;
        Material PlanetMaterial => proxy.GetComponent<Renderer>().sharedMaterial;

        void CloseScene()
        {
            StopWalking();
            content?.Dispose();
            content=null;
        }

        void Survey(PlanetVector target,PlanetVector eye)
        {
            pendingWheel=0;
            StopWalking();
            SetMovementMode(true);
            AltitudeMeters = eye.Length-PlanetDetail.EarthRadiusMeters;
            radial = eye.Unit;
            heading = Tangent(target-eye,radial);
            movementPitchDegrees = Math.Asin((target-eye).Unit.Dot(radial))*180/Math.PI;
            ResumeMovementLook();
            UpdateCamera();
        }

        void FollowBridges(PlanetVector position) => Viaducts?.Follow(position,Flight!=null);

        public void SetWalking(bool enabled)
        {
            if (enabled == (Walker != null)) return;
            if (enabled)
            {
                var world = SphericalRoadNetwork.Instance;
                if (world == null) throw new InvalidOperationException("Ground partition is not ready");
                SetMovementMode(true);
                movementPitchDegrees = -12;
                if(content is PlayWorld && AltitudeMeters>CityStream.LoadAltitude)
                    SetAltitudeMeters(CityStream.LoadAltitude);
                // Select the first solid surface below the eye. This also
                // handles negative elevations and covered streets.
                double level=0;
                Flight?.WalkingAt(PositionMeters,true);
                Physics.SyncTransforms();
                var frame=Space.Frame;
                var ray=new Ray(frame.ToLocal(PositionMeters),frame.ToLocalDirection(radial*(-1)));
                if(Physics.Raycast(ray,out var hit,50000))
                    level=frame.ToGlobal(hit.point).Length-PlanetDetail.EarthRadiusMeters;
                Walker = new PlanetWalker(world.Cells,Space,radial,level,content?.GroundFilter,Flight);
                ReadWalker();
            }
            else StopWalking();
            ResumeMovementLook();
            UpdateCamera();
        }

        void ReadWalker()
        {
            FollowBridges(Walker.Feet);
            radial = Walker.Feet.Unit;
            heading = Tangent(heading,radial);
            AltitudeMeters = Walker.Feet.Length - PlanetDetail.EarthRadiusMeters + PlanetWalker.EyeHeight;
        }

        void StopWalking()
        {
            EndWalkTools();
            Walker?.Dispose();
            Walker = null;
        }

        public void SetMovementMode(bool enabled)
        {
            if(enabled && Mapping) SetAtlas(AtlasLayer.Off);
            if (movementMode == enabled) return;
            dragging = false;
            previousMouse = Input.mousePosition;
            if (enabled)
            {
                CaptureMovement();
                ReadFrame(out _, out heading, out var forward);
                radial = forward * -1;
                movementPitchDegrees = -90;
            }
            else
            {
                CloseScene();
                if(AltitudeMeters<MinHeight) AltitudeMeters=2000;
                var right = radial.Cross(heading).Unit;
                SetDoubleRotationFromFrame(right.X, right.Y, right.Z, heading.X, heading.Y, heading.Z,
                    -radial.X, -radial.Y, -radial.Z);
                movementLookPaused = false;
                Cursor.lockState = previousCursorLockState;
                Cursor.visible = previousCursorVisible;
            }
            movementMode = enabled;
            UpdateCamera();
        }

        public void ApplyMovementLook(Vector2 delta)
        {
            if (!movementMode) return;
            double yaw = delta.x * DegreesPerPixel * (Math.PI / 180.0);
            heading = Tangent(heading.Rotated(radial, Math.Sin(yaw), Math.Cos(yaw)), radial);
            movementPitchDegrees = Math.Max(-90, Math.Min(90, movementPitchDegrees + delta.y * DegreesPerPixel));
        }

        static PlanetVector Tangent(PlanetVector v, PlanetVector normal) => (v - normal * v.Dot(normal)).Unit;

        double LocalBed() => content?.GroundLevel(PositionMeters) ?? 0;

        public void MoveOnSurface(Vector2 input, double deltaTime)
        {
            if (!movementMode || deltaTime <= 0) return;
            if (Walker != null)
            {
                Walker.Step(heading,input,(float)deltaTime);
                ReadWalker();
                return;
            }
            double x = input.x, z = input.y;
            double length = Math.Sqrt(x*x + z*z);
            if (length == 0) return;
            var direction = (radial.Cross(heading) * x + heading * z).Unit;
            double clearance=AltitudeMeters-LocalBed();
            // Keep flight controls independent of single-building residency.
            double speed=content is PlayWorld && AltitudeMeters<=12000 ? FlightSpeed :
                Math.Max(MinHeight,clearance)*MovementSpeedPerAltitude;
            double distance = speed * deltaTime * Math.Min(1, length);
            double angle = distance / (PlanetDetail.EarthRadiusMeters + AltitudeMeters);
            double sin = Math.Sin(angle), cos = Math.Cos(angle);
            var axis = radial.Cross(direction).Unit;
            var next=(radial*cos+direction*sin).Unit;
            if(Flight!=null && AltitudeMeters<0)
            {
                // Sample the swept path even on a low frame rate. A rock rib
                // between two chambers can be much thinner than one fly step.
                int steps=(int)Math.Ceiling(distance/.5);
                for(int i=1;i<=steps;i++)
                {
                    var n=(radial+(next-radial)*((double)i/steps)).Unit;
                    if(!Flight.Air(n,AltitudeMeters,out var low,out var high) ||
                        AltitudeMeters<low+.3 || AltitudeMeters>high-.3) return;
                }
            }
            radial=next;
            if(Flight==null && AltitudeMeters<MinHeight) AltitudeMeters=Math.Max(AltitudeMeters,LocalBed()+MinHeight);
            heading = Tangent(heading.Rotated(axis, sin, cos), radial);
        }

        public void GetRadial(out double x, out double y, out double z)
        {
            var n = radial;
            if (!movementMode)
            {
                ReadFrame(out _, out _, out var forward);
                n = forward * -1;
            }
            x = n.X; y = n.Y; z = n.Z;
        }

        void ApplyOrbitDrag(Vector2 delta)
        {
            SyncDoubleRotation();
            double sensitivity = DegreesPerPixel * Math.Min(AltitudeMeters / InitialHeight, 50);
            double halfRadiansPerPixel = sensitivity * (Math.PI / 360.0);
            double yaw = delta.x * halfRadiansPerPixel;
            double pitch = -delta.y * halfRadiansPerPixel;
            // Right multiplication rotates in the current camera frame: yaw, then pitch.
            // Sin retains tiny rotations even when Cos rounds to one.
            MultiplyOrbit(0.0, Math.Sin(yaw), 0.0, Math.Cos(yaw));
            MultiplyOrbit(Math.Sin(pitch), 0.0, 0.0, Math.Cos(pitch));
            NormalizeDoubleRotation();
            PublishOrbitRotation();
        }

        void ReadFrame(out PlanetVector right, out PlanetVector up, out PlanetVector forward)
        {
            if (movementMode)
            {
                double pitch = movementPitchDegrees * (Math.PI / 180);
                right = radial.Cross(heading).Unit;
                forward = heading * Math.Cos(pitch) + radial * Math.Sin(pitch);
                up = forward.Cross(right).Unit;
                return;
            }
            SyncDoubleRotation();
            right = new PlanetVector(1 - 2*(orbitY*orbitY + orbitZ*orbitZ),
                2*(orbitX*orbitY + orbitZ*orbitW), 2*(orbitX*orbitZ - orbitY*orbitW));
            up = new PlanetVector(2*(orbitX*orbitY - orbitZ*orbitW),
                1 - 2*(orbitX*orbitX + orbitZ*orbitZ), 2*(orbitY*orbitZ + orbitX*orbitW));
            forward = right.Cross(up).Unit;
        }

        void SetDoubleRotationFromFrame(double rx, double ry, double rz,
            double ux, double uy, double uz, double fx, double fy, double fz)
        {
            FrameToQuaternion(rx, ry, rz, ux, uy, uz, fx, fy, fz,
                out orbitX, out orbitY, out orbitZ, out orbitW);
            NormalizeDoubleRotation();
            doubleRotationInitialized = true;
            PublishOrbitRotation();
        }

        static void FrameToQuaternion(double rx, double ry, double rz,
            double ux, double uy, double uz, double fx, double fy, double fz,
            out double x, out double y, out double z, out double w)
        {
            double m00 = rx, m01 = ux, m02 = fx;
            double m10 = ry, m11 = uy, m12 = fy;
            double m20 = rz, m21 = uz, m22 = fz;
            double trace = m00 + m11 + m22;
            if (trace > 0.0)
            {
                double s = Math.Sqrt(trace + 1.0) * 2.0;
                w = 0.25 * s; x = (m21 - m12) / s; y = (m02 - m20) / s; z = (m10 - m01) / s;
            }
            else if (m00 > m11 && m00 > m22)
            {
                double s = Math.Sqrt(1.0 + m00 - m11 - m22) * 2.0;
                w = (m21 - m12) / s; x = 0.25 * s; y = (m01 + m10) / s; z = (m02 + m20) / s;
            }
            else if (m11 > m22)
            {
                double s = Math.Sqrt(1.0 + m11 - m00 - m22) * 2.0;
                w = (m02 - m20) / s; x = (m01 + m10) / s; y = 0.25 * s; z = (m12 + m21) / s;
            }
            else
            {
                double s = Math.Sqrt(1.0 + m22 - m00 - m11) * 2.0;
                w = (m10 - m01) / s; x = (m02 + m20) / s; y = (m12 + m21) / s; z = 0.25 * s;
            }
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
            double length = Math.Sqrt(orbitX * orbitX + orbitY * orbitY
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
            ReadFrame(out var r, out var u, out var f);
            rx = r.X; ry = r.Y; rz = r.Z;
            ux = u.X; uy = u.Y; uz = u.Z;
            fx = f.X; fy = f.Y; fz = f.Z;
        }

        void UpdateCamera()
        {
            ReadFrame(out var right, out var up, out var forward);
            Right = right; Up = up; Forward = forward;
            Normal = movementMode ? radial : forward * -1;
            if (Space == null) Space = new PlanetSpace(Normal, movementMode ? heading : up);
            else Space.Follow(Normal);
            Atlas?.FollowRelief();
            var frame = Space.Frame;
            // Set the local sun before the city renders its shadow map.
            if(sun!=null)
            {
                if ((frame.Origin-lightFrameOrigin).LengthSquared!=0)
                {
                    sun.transform.parent.rotation=Quaternion.Inverse(frame.Rotation);
                    lightFrameOrigin=frame.Origin;
                }
                atmosphere ??= new PlanetAtmosphere();
                atmosphere.Bind(-sun.transform.forward,sun.enabled ? sun.color*sun.intensity : Color.black,
                    !InTest && (!Mapping || Atlas.InRelief));
            }
            var world=SphericalRoadNetwork.Instance;
            if(Application.isPlaying && world!=null && proxy!=null && !Mapping)
            {
                content ??= new PlayWorld(world,Space,PlanetMaterial);
                content.Follow(PositionMeters,movementMode,Walker!=null);
            }
            transform.SetPositionAndRotation(frame.ToLocal(PositionMeters),
                Quaternion.LookRotation(frame.ToLocalDirection(forward), frame.ToLocalDirection(up)));

            if (viewCamera == null || proxy == null) return;
            float height = (float)AltitudeMeters;
            // A person standing on the 300 m deck still needs centimetre near clipping.
            viewCamera.nearClipPlane = Flight!=null ? (Walker!=null ? .03f : .35f) : Mathf.Max(0.03f, (height - 1000f) * 0.01f);
            viewCamera.farClipPlane = height * 1.1f + (float)(2 * PlanetDetail.EarthRadiusMeters);
            float tan = Mathf.Tan(viewCamera.fieldOfView * Mathf.Deg2Rad * 0.5f);
            float distance = Mathf.Max(1, 2 * viewCamera.nearClipPlane);
            proxy.localPosition = Vector3.forward * distance;
            proxy.localScale = new Vector3(2 * distance * tan * viewCamera.aspect, 2 * distance * tan, 1);

            if (sun != null)
            {
                var sunlight=sun.transform.localRotation*Vector3.back;
                var direction=content?.Illuminate(sunlight) ?? sunlight;
                Shader.SetGlobalVector("_PlanetLightDirection", direction);
                Shader.SetGlobalColor("_PlanetSunColor", sun.enabled ? sun.color * sun.intensity : Color.black);
            }
            Shader.SetGlobalFloat("_PlanetAmbientLight", 0.08f);
        }

        void OnPreCull()
        {
            var world=SphericalRoadNetwork.Instance;
            if(!Application.isPlaying || world==null || !world.Administration.IsCompletedSuccessfully ||
                InTest || AltitudeMeters<0 || AltitudeMeters>RegionalPlan.Range ||
                (Mapping ? !Atlas.InRelief : content is not PlayWorld))
            {
                horizon?.Dispose();
                horizon=null;
                return;
            }
            horizon ??= new CityHorizon(viewCamera,world);
            horizon.Prepare(Space.Frame,Flight!=null,Mapping ? Atlas.ReliefUsesEnabled :
                ((PlayWorld)content).UsesEnabled,Viaducts?.ResidentDeck ?? 0);
        }

        void OnRenderImage(RenderTexture source,RenderTexture target)
        {
            // Validation passes encode cell IDs or coverage in colour.
            var planet=proxy!=null ? PlanetMaterial : null;
            if(atmosphere==null || planet==null || !planet.HasProperty("_AuditFarView") ||
                planet.GetInt("_AuditFarView")!=0 ||
                planet.GetInt("_AuditCellContainment")!=0 || planet.GetInt("_AuditTransport")!=0)
                Graphics.Blit(source,target);
            else atmosphere.Composite(source,target);
        }

        void OnDisable()
        {
            horizon?.Dispose();
            horizon=null;
            atmosphere?.Dispose();
            atmosphere=null;
            Atlas?.Dispose();
            Atlas=null;
            CloseScene();
            dragging = false;
            if (movementMode)
            {
                Cursor.lockState = previousCursorLockState;
                Cursor.visible = previousCursorVisible;
            }
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        bool PointerOverControls()
        {
            Vector3 mouse = Input.mousePosition;
            if(Mapping) return Atlas.OverPanel(mouse);
            return ToolsOpen;
        }

        void OnGUI()
        {
            if(initialView)
            {
                GUI.DrawTexture(new Rect(0,0,Screen.width,Screen.height),Texture2D.blackTexture);
                GUI.Box(new Rect(Screen.width*.5f-135,Screen.height*.5f-20,270,40),"FINITY    /    Building the city...");
                return;
            }
            if(ToolsOpen) { DrawTools(); return; }
            DrawGuide();
            if(Mapping)
            {
                Atlas.Draw();
                return;
            }
            if(Flight!=null) DrawFlight();
            if(!DrawSceneBadge() && (!hideFlightPanel || movementLookPaused))
                GUI.Box(new Rect(16,Screen.height-46,movementLookPaused ? 248 : 112,28),
                    movementLookPaused ? "Click to resume     /     M   Menu" : "M    Menu");
        }

    }
}
