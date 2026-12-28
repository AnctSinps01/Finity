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
        public PlanetWalker Walker { get; private set; }
        public RampSite Ramp { get; private set; }
        public BridgeStream Viaducts { get; private set; }
        PlanetVector radial, heading;
        double movementPitchDegrees = -90.0;
        bool movementLookPaused;
        CursorLockMode previousCursorLockState;
        bool previousCursorVisible;
        Vector3 previousMouse;
        Vector3 pressPosition;
        bool moved;
        public InfillStream Infill { get; private set; }
        public DistrictStream District { get; private set; }
        public AtlasView Atlas { get; private set; }
        public bool Mapping => Atlas!=null && Atlas.Active;
        bool dragging;
        Camera viewCamera;
        Transform proxy;
        Light sun;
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
            AdvanceSun();
            if(Input.GetKeyDown(KeyCode.M) && SphericalRoadNetwork.Instance!=null)
                SetAtlas(Mapping ? AtlasLayer.Off : AtlasLayer.Resources);
            else if(Mapping && Input.GetKeyDown(KeyCode.Escape)) SetAtlas(AtlasLayer.Off);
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

            float wheel = Input.mouseScrollDelta.y;
            if (Walker == null && Atlas?.Growth == null && Mathf.Abs(wheel) > 0.001f)
            {
                double bed=LocalBed();
                double h=Math.Max(MinHeight,AltitudeMeters-bed)*Math.Exp(-wheel*WheelExponent);
                AltitudeMeters=bed+Math.Clamp(h,Mapping ? 2000 : MinHeight,Mapping ? 6*PlanetDetail.EarthRadiusMeters : MaxHeight);
            }

            UpdateCamera();
        }

        public void SetAtlas(AtlasLayer layer)
        {
            dragging=false;
            if(layer!=AtlasLayer.Off)
            {
                EndExploration();
                if(movementMode) SetMovementMode(false);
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

        internal void FocusAtlas(PlanetVector point,double height,PlanetVector? north=null)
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
            AltitudeMeters = Math.Clamp(meters, MinHeight, MaxHeight);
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
            movementLookPaused = false;
            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
        }

        public bool MovementMode => movementMode;

        public void StartRampWalk()
        {
            EndExploration();
            var world = SphericalRoadNetwork.Instance;
            if (world == null) throw new InvalidOperationException("Ground partition is not ready");
            var site = RampSite.Locate(world.Cells);
            StopWalking();
            SetMovementMode(true);
            radial = site.SurfacePoint(0,-34).Unit;
            heading = Tangent(site.Forward,radial);
            movementPitchDegrees = -3;
            Walker = new PlanetWalker(world.Cells,Space,radial);
            Ramp = new RampSite(world.Cells,site,Walker,Space);
            Physics.SyncTransforms();
            ReadWalker();
            ResumeMovementLook();
            UpdateCamera();
        }

        public void StartBridgeWalk(BridgeArc arc,double station,double across=0,bool below=false)
        {
            EndExploration();
            StopWalking();
            SetMovementMode(true);
            radial = arc.Point(station,across).Unit;
            heading = arc.Right.Cross(radial).Unit;
            movementPitchDegrees = below ? 24 : -5;
            double height = below ? 0 : arc.Height;
            Space.Follow(radial);
            FollowBridges(radial*(PlanetDetail.EarthRadiusMeters+height));
            Walker = new PlanetWalker(SphericalRoadNetwork.Instance.Cells,Space,radial,height);
            ReadWalker();
            ResumeMovementLook();
            UpdateCamera();
        }

        public void VisitTransfer(bool survey=false)
        {
            EndExploration();
            var world=SphericalRoadNetwork.Instance;
            var site=world.Bridges.Transfer.Frame;
            StopWalking();
            SetMovementMode(true);
            var eye=site.ToGlobal(survey ? new Vector3(290,165,-65) : new Vector3(-TransferPier.Lane,0,-24));
            radial=eye.Unit;
            heading=Tangent(survey ? site.ToGlobal(Vector3.up*150)-eye : site.Forward,radial);
            movementPitchDegrees=survey ? -3 : 2;
            AltitudeMeters=eye.Length-PlanetDetail.EarthRadiusMeters;
            Space.Follow(radial);
            FollowBridges(eye);
            if(!survey)
            {
                Walker=new PlanetWalker(world.Cells,Space,radial);
                ReadWalker();
            }
            ResumeMovementLook();
            UpdateCamera();
        }

        public void Explore(PlanetVector location)
        {
            var world=SphericalRoadNetwork.Instance;
            var selected=location.Unit;
            var frame=new PlanetFrame(selected,new PlanetVector(0,1,0));
            double altitude=Math.Clamp(0.67*world.Plan.Query(selected).ThicknessKm*1000+700,1350,6100);
            Survey(frame.Origin,frame.SurfacePoint(0,-720,altitude));
            Infill ??= new InfillStream(world,Space);
            UpdateCamera();
        }

        public void EndExploration()
        {
            Infill?.Dispose();
            Infill=null;
        }

        public void VisitDistrict(int index)
        {
            EndExploration();
            var d=SphericalRoadNetwork.Instance.Districts.All[index];
            var eye=index==0 ? d.Point(5700,-12600,12400) : index==2 ? d.Point(510,-715,590) : d.Point(1200,-1720,1840);
            if(index>=3) eye=d.Point(2260,-3030,2730);
            Survey(d.Point(0,0,index==0 ? -600 : index==2 ? 64 : 300),eye);
        }

        public void StartQuarryWalk()
        {
            EndExploration();
            var world=SphericalRoadNetwork.Instance;
            var mine=world.Districts.All[0];
            StopWalking();
            SetMovementMode(true);
            District?.InspectEra(5);
            route=new RouteGuide(mine);
            radial=mine.Point(8890,0).Unit;
            heading=Tangent(mine.Frame.Right*(-1),radial);
            movementPitchDegrees=-15;
            AltitudeMeters=PlanetWalker.EyeHeight;
            UpdateCamera();
            Walker=new PlanetWalker(world.Cells,Space,radial);
            ReadWalker();
            ResumeMovementLook();
            UpdateCamera();
        }

        public void StartCityWalk()
        {
            EndExploration();
            var site=SphericalRoadNetwork.Instance.Plan.Belt.Sites[3];
            District?.InspectEra(5);
            StartBridgeWalk(site.Trunk,site.Station,143);
            route=new RouteGuide(SphericalRoadNetwork.Instance.Districts.All[1]);
            heading=Tangent(site.Frame.Right,radial);
            movementPitchDegrees=-4;
            UpdateCamera();
        }

        public void VisitBridge(int tier,bool below=false)
        {
            var (arc,s) = SphericalRoadNetwork.Instance.Bridges.Crossing(tier);
            double entry = s-(below ? 155 : 390);
            if (tier==0 && !below) entry = Math.Round(entry/1000)*1000-9;
            StartBridgeWalk(arc,entry,below ? 0 : arc.Width*0.5-7,below);
        }

        public void VisitBend()
        {
            var arc = SphericalRoadNetwork.Instance.Bridges.RailPreview;
            StartBridgeWalk(arc,arc.Length-arc.BendEntry,arc.Width*0.5-7);
        }

        public void SurveyBridge(bool junction)
        {
            EndExploration();
            var atlas=SphericalRoadNetwork.Instance.Bridges;
            if(junction)
            {
                var arc=atlas.RailPreview;
                Survey(arc.Point(arc.Length),arc.Point(arc.Length-750,350,1030));
                return;
            }
            var (low,s)=atlas.Crossing(2);
            Survey(low.Point(s),low.Point(s-490,-390,255));
        }

        public void SurveyFlyover()
        {
            EndExploration();
            var arc=SphericalRoadNetwork.Instance.Bridges.RailPreview;
            double s=(arc.FlyStart+arc.FlyEnd)*0.5;
            Survey(arc.Point(s),arc.Point(s-420,520,245));
        }

        void Survey(PlanetVector target,PlanetVector eye)
        {
            StopWalking();
            SetMovementMode(true);
            AltitudeMeters = eye.Length-PlanetDetail.EarthRadiusMeters;
            radial = eye.Unit;
            heading = Tangent(target-eye,radial);
            movementPitchDegrees = Math.Asin((target-eye).Unit.Dot(radial))*180/Math.PI;
            ResumeMovementLook();
            UpdateCamera();
        }

        void FollowBridges(PlanetVector position)
        {
            if(Mapping)
            {
                Viaducts?.Follow(Normal*(PlanetDetail.EarthRadiusMeters+InitialHeight));
                return;
            }
            var world = SphericalRoadNetwork.Instance;
            if (!Application.isPlaying || world==null || proxy==null) return;
            Viaducts ??= new BridgeStream(world.Bridges,Space,proxy.GetComponent<Renderer>().sharedMaterial);
            Viaducts.Follow(position);
        }

        public void SetWalking(bool enabled)
        {
            if (enabled == (Walker != null)) return;
            if (enabled)
            {
                var world = SphericalRoadNetwork.Instance;
                if (world == null) throw new InvalidOperationException("Ground partition is not ready");
                SetMovementMode(true);
                movementPitchDegrees = -12;
                // Select the first solid surface below the eye. This also
                // handles negative elevations and covered streets.
                double level=0;
                if(District?.Current!=null)
                {
                    var frame=Space.Frame;
                    var ray=new Ray(frame.ToLocal(PositionMeters),frame.ToLocalDirection(radial*(-1)));
                    if(District.Collider.Raycast(ray,out var hit,50000))
                        level=frame.ToGlobal(hit.point).Length-PlanetDetail.EarthRadiusMeters;
                }
                if(Infill!=null) level=Math.Max(level,Infill.SurfaceBelow(PositionMeters));
                Walker = new PlanetWalker(world.Cells,Space,radial,level);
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
            StudyHour=null;
            route=null;
            returnStatus=null;
            Ramp?.Dispose();
            Ramp = null;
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
                previousCursorLockState = Cursor.lockState;
                previousCursorVisible = Cursor.visible;
                movementLookPaused = false;
                Cursor.lockState = CursorLockMode.Locked;
                Cursor.visible = false;
                ReadFrame(out _, out heading, out var forward);
                radial = forward * -1;
                movementPitchDegrees = -90;
            }
            else
            {
                StopWalking();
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

        double LocalBed()
        {
            if(!movementMode || District?.Current?.Sample!=0) return 0;
            var p=District.Current.Local(PositionMeters);
            return Quarry.Level(p.x,p.z);
        }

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
            double distance = Math.Max(MinHeight,clearance) * MovementSpeedPerAltitude * deltaTime * Math.Min(1, length);
            double angle = distance / (PlanetDetail.EarthRadiusMeters + AltitudeMeters);
            double sin = Math.Sin(angle), cos = Math.Cos(angle);
            var axis = radial.Cross(direction).Unit;
            radial = (radial * cos + direction * sin).Unit;
            if(AltitudeMeters<MinHeight) AltitudeMeters=Math.Max(AltitudeMeters,LocalBed()+MinHeight);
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
            FollowBridges(PositionMeters);
            if(Application.isPlaying && SphericalRoadNetwork.Instance!=null && proxy!=null)
            {
                District ??= new DistrictStream(Space,SphericalRoadNetwork.Instance.Districts,
                    proxy.GetComponent<Renderer>().sharedMaterial);
                District.Follow(PositionMeters,Mapping);
                Infill?.Follow(PositionMeters);
            }
            var frame = Space.Frame;
            transform.SetPositionAndRotation(frame.ToLocal(PositionMeters),
                Quaternion.LookRotation(frame.ToLocalDirection(forward), frame.ToLocalDirection(up)));

            if (viewCamera == null || proxy == null) return;
            float height = (float)AltitudeMeters;
            // A person standing on the 300 m deck still needs centimetre near clipping.
            viewCamera.nearClipPlane = Mathf.Max(0.03f, (height - 1000f) * 0.01f);
            viewCamera.farClipPlane = height * 1.1f + (float)(2 * PlanetDetail.EarthRadiusMeters);
            float tan = Mathf.Tan(viewCamera.fieldOfView * Mathf.Deg2Rad * 0.5f);
            float distance = Mathf.Max(1, 2 * viewCamera.nearClipPlane);
            proxy.localPosition = Vector3.forward * distance;
            proxy.localScale = new Vector3(2 * distance * tan * viewCamera.aspect, 2 * distance * tan, 1);

            if (sun != null)
            {
                // The sun's local rotation stays in planetary axes when the tangent frame changes.
                if ((frame.Origin - lightFrameOrigin).LengthSquared != 0)
                {
                    sun.transform.parent.rotation = Quaternion.Inverse(frame.Rotation);
                    lightFrameOrigin = frame.Origin;
                }
                var direction=StudyHour.HasValue && District?.Current?.Sample==1 ?
                    LightAt(District.Current,StudyHour.Value).Float : sun.transform.localRotation*Vector3.back;
                Shader.SetGlobalVector("_PlanetLightDirection", direction);
                Ramp?.UpdateSun(direction);
                District?.SetLight(direction);
                Infill?.SetLight(direction);
                Viaducts?.UpdateSun(direction,District);
                Shader.SetGlobalColor("_PlanetSunColor", sun.enabled ? sun.color * sun.intensity : Color.black);
            }
            Shader.SetGlobalFloat("_PlanetAmbientLight", 0.08f);
        }

        void OnDisable()
        {
            Atlas?.Dispose();
            Atlas=null;
            StopWalking();
            EndExploration();
            District?.Dispose();
            District=null;
            Viaducts?.Dispose();
            Viaducts = null;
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
            return mouse.x >= 12f && mouse.x <= 442f && Screen.height - mouse.y >= 12f
                && Screen.height - mouse.y <= (District?.Current?.Sample==1 ? 278f : 248f);
        }

        RouteGuide route;
        void OnGUI()
        {
            if(Walker!=null && route!=null && District?.Current==route.Plan)
                route.Draw(Walker.Feet,heading);
            if(Mapping)
            {
                Atlas.Draw();
                return;
            }
            GUILayout.BeginArea(new Rect(12f, 12f, 430f, District?.Current?.Sample==1 ? 266f : 236f), GUI.skin.box);
            GUILayout.BeginHorizontal();
            GUILayout.Label("Finity | Spherical preview");
            GUI.enabled = SphericalRoadNetwork.Instance!=null;
            if(GUILayout.Button("World atlas   [M]")) SetAtlas(AtlasLayer.Resources);
            GUI.enabled=true;
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(movementMode ? "Orbit mode" : "Movement mode"))
                SetMovementMode(!movementMode);
            GUI.enabled = SphericalRoadNetwork.Instance != null;
            if (GUILayout.Button(Walker == null ? "Walk here" : "Free movement"))
                SetWalking(Walker == null);
            if (GUILayout.Button(Ramp == null ? "Ramp walk" : "Restart ramp"))
                StartRampWalk();
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("100 m")) VisitBridge(2);
            if (GUILayout.Button("200 m")) VisitBridge(1);
            if (GUILayout.Button("300 m")) VisitBridge(0);
            if (GUILayout.Button("Below")) VisitBridge(2,true);
            if (GUILayout.Button("Crossing")) SurveyBridge(false);
            if (GUILayout.Button("Junction")) SurveyBridge(true);
            if (GUILayout.Button("Bend")) VisitBend();
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            GUI.enabled = SphericalRoadNetwork.Instance?.Bridges.Transfer!=null;
            if (GUILayout.Button("Transfer 02   |   Ground entrance")) VisitTransfer();
            if (GUILayout.Button("Tower view")) VisitTransfer(true);
            GUI.enabled = SphericalRoadNetwork.Instance?.Bridges.RailPreview!=null;
            if (GUILayout.Button("Flyover")) SurveyFlyover();
            GUI.enabled = true;
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            GUI.enabled=SphericalRoadNetwork.Instance!=null;
            if(GUILayout.Button("Open cut")) VisitDistrict(0);
            if(GUILayout.Button("Terraces")) VisitDistrict(1);
            if(GUILayout.Button("Old city")) VisitDistrict(2);
            if(GUILayout.Button("F04  |  Walk")) StartCityWalk();
            if(GUILayout.Button("Pit walk")) StartQuarryWalk();
            GUI.enabled=true;
            GUILayout.EndHorizontal();
            ReturnButtons();
            if(District?.Current?.Sample==1) SunControls();
            if (Ramp != null && SphericalRoadNetwork.Instance != null)
            {
                var id = SphericalRoadNetwork.Instance.Cells.GetCellId(Walker.Feet);
                GUILayout.Label($"Eye: {AltitudeMeters:F2} m  |  Root: {id.Ancestor(1).Path:X2}  |  Cell: {id}");
            }
            else GUILayout.Label(Walker == null ? $"Altitude: {AltitudeMeters:N1} m | Wheel: exponential altitude"
                : $"Walking  |  Eye: {AltitudeMeters:F2} m  |  Ground cells: {Walker.Stream.Active.Count}");
            GUILayout.Label(movementMode
                ? (movementLookPaused
                    ? "Esc released mouse | Click outside controls to resume"
                    : "Mouse: look | WASD: move | Esc: release mouse")
                : "LMB-drag: orbit | Wheel: exponential altitude");
            if(District?.Current!=null)
            {
                var d=District.Current;
                var p=d.Local(Walker==null ? PositionMeters : Walker.Feet);
                var ground=d.Footing(p.x,p.z,p.y);
                var stats=District.Summary;
                GUILayout.Label(returnStatus ?? (Walker==null ?
                    $"{d.Id}   |   Era {District.Era}    {stats.Count} volumes    {stats.Footprint/1e6:F2} km²    {stats.Removed} removed" :
                    $"{d.Id}   |   {ground?.Id ?? "District"}    {p.y:F1} m"));
            }
            else if(Infill!=null)
                GUILayout.Label($"Survey   |   {Infill.Count} cells   {Infill.Volumes} volumes   {Infill.Colliders} colliders   M to exit");
            else if (Viaducts?.PierCollider!=null && Walker!=null)
                GUILayout.Label("Transfer 02    |    Yellow: stairs / bridges    |    Blue: spiral ramp");
            else GUILayout.Label(Ramp == null ? SphericalRoadNetwork.Status
                : "Transfer 01    |    Left: upper deck +6 m    |    Right: underpass");
            GUILayout.EndArea();
        }
    }
}
