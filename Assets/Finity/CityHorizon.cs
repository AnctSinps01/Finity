using System;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Rendering;

namespace FinityDemo
{
    // The camera owns one rolling neighbourhood across the globe / flight
    // handoff. Planning uses doubles on a worker. Only this class touches GPU
    // resources, on the main thread just before the game camera renders.
    internal sealed class CityHorizon : IDisposable
    {
        readonly Camera camera;
        readonly HorizonPlan planner;
        readonly RegionalPlan regional;
        readonly CityHorizon outer;
        public float OuterRange=>outer?.Range ?? 0;
        readonly ComputeShader select;
        readonly Material material;
        readonly BuildingUseView uses;
        readonly Mesh cube;
        // Each slice is a multiple of the compute group size. The two
        // half-float atlases together cost as much as one RFloat atlas.
        const int Slice=65536;
        readonly int casterKernel,repackKernel;
        readonly MaterialPropertyBlock castProps=new();
        RenderTexture sunlight,working;
        readonly RenderTexture paths;
        Vector3 lastEye,lastSun,lastEnergy;
        PlanetFrame shadowFrame;
        Vector3 castingSun;
        float castingAltitude;
        int cursor,sliceSize;
        readonly CommandBuffer draw=new CommandBuffer {name="Finity / city horizon"};
        readonly CommandBuffer cast=new CommandBuffer {name="Finity / district shadows"};
        readonly ComputeBuffer visibleArgs,edgeArgs,shadowArgs;
        ComputeBuffer blocks,axes,visible,edge,casters;
        ComputeBuffer spare,incoming,runs;
        int revision;
        readonly Plane[] planes=new Plane[6];
        readonly Vector4[] equations=new Vector4[6];
        CancellationTokenSource cancellation;
        Task<HorizonPlan.Snapshot> pending;
        PlanetFrame loading;
        int loadingRadius;
        PlanetFrame basis;
        Vector3 previousSun;
        bool shadowDirty;
        float shadowAltitude;
        int radius;
        bool attached,rowsOnly;
        public int Count { get; private set; }
        public int Groups { get; private set; }
        public int Rows { get; private set; }
        public int Buildings { get; private set; }
        public int Decks { get; private set; }
        public int Spans { get; private set; }
        public float Range { get; private set; }
#if UNITY_EDITOR
        public int Uploaded { get; private set; }
        public int Revision=>revision;
        public bool ShadowReady=>!shadowDirty && cursor==0 && sunlight.IsCreated();
        public int ReadRegionalCount()=>outer?.ReadVisibleCount() ?? 0;
        public int ReadVisibleCount()
        {
            if(!attached) return 0;
            var args=new uint[5];
            visibleArgs.GetData(args);
            int inside=(int)args[1];
            edgeArgs.GetData(args);
            return inside+(int)args[1];
        }
#endif

        public CityHorizon(Camera camera,SphericalRoadNetwork world,bool distant=false)
        {
            this.camera=camera;
            var cities=world.Administration.Result.Cities;
            if(distant)
            {
                regional=new RegionalPlan(world.Cells,cities);
                draw.name="Finity / regional blocks";
            }
            else
            {
                planner=new HorizonPlan(world.Cells,cities,world.Bridges.Arcs);
                outer=new CityHorizon(camera,world,true);
            }
            select=UnityEngine.Object.Instantiate(Resources.Load<ComputeShader>("CityCull"));
            material=new Material(Shader.Find("Finity/CityHorizon")) {enableInstancing=true};
            if(distant) material.EnableKeyword("REGIONAL");
            uses=new BuildingUseView(material);
            cube=new Mesh {name="Horizon unit box"};
            var corners=new Vector3[8];
            for(int i=0;i<8;i++) corners[i]=new Vector3(i&1,(i>>1)&1,(i>>2)&1);
            cube.vertices=corners;
            // Both passes mirror these faces to the visible corner.
            cube.triangles=new[]{
                0,2,3,0,3,1,  0,4,6,0,6,2,  0,1,5,0,5,4
            };
            visibleArgs=Args(18);
            edgeArgs=Args(18);
            repackKernel=select.FindKernel("Repack");
            if(distant) return;
            // Two 64 x 32 angular/range tables side by side, 20 height slices.
            paths=new RenderTexture(128,640,0,RenderTextureFormat.ARGBHalf,RenderTextureReadWrite.Linear)
            {
                name="City aerial perspective",filterMode=FilterMode.Bilinear,wrapMode=TextureWrapMode.Clamp
            };
            shadowArgs=Args(18);
            casterKernel=select.FindKernel("SelectCasters");
            sunlight=Atlas();
            working=Atlas();
        }

        static RenderTexture Atlas()
        {
            return new RenderTexture(4096,4096,0,RenderTextureFormat.RHalf,RenderTextureReadWrite.Linear)
            {
                name="District sunlight",filterMode=FilterMode.Point,wrapMode=TextureWrapMode.Clamp
            };
        }

        static ComputeBuffer Args(uint indices)
        {
            var args=new ComputeBuffer(1,5*sizeof(uint),ComputeBufferType.IndirectArguments);
            args.SetData(new uint[]{indices,0,0,0,0});
            return args;
        }

        static void Reserve(ref ComputeBuffer buffer,int count,int stride)
        {
            if(buffer!=null && buffer.count>=count) return;
            buffer?.Release();
            buffer=new ComputeBuffer(Mathf.NextPowerOfTwo(Math.Max(1,count)),stride);
        }

        void UploadBlocks(HorizonPlan.Snapshot data)
        {
            if(data.Runs.Count==0)
            {
                Reserve(ref blocks,Count,24);
                blocks.SetData(data.Blocks);
                return;
            }
            Reserve(ref spare,Count,24);
            Reserve(ref runs,data.Runs.Count,16);
            Reserve(ref incoming,data.Blocks.Count,24);
            runs.SetData(data.Runs);
            if(data.Blocks.Count>0) incoming.SetData(data.Blocks);
            select.SetBuffer(repackKernel,"_Blocks",blocks);
            select.SetBuffer(repackKernel,"_Incoming",incoming);
            select.SetBuffer(repackKernel,"_Runs",runs);
            select.SetBuffer(repackKernel,"_Next",spare);
            select.SetInt("_RunCount",data.Runs.Count);
            select.Dispatch(repackKernel,256,(data.Runs.Count+255)/256,1);
            (spare,blocks)=(blocks,spare);
        }

        void Upload(HorizonPlan.Snapshot data)
        {
            selectionValid=false;
            radius=data.Radius;
            rowsOnly=data.RowsOnly;
            basis=data.Basis;
            Count=data.Count;
            revision=Count==0 ? 0 : data.Revision;
#if UNITY_EDITOR
            Uploaded=data.Blocks.Count;
#endif
            Rows=data.Rows;
            Groups=data.Batches;
            Buildings=data.Singles;
            Decks=data.Decks;
            Spans=data.Spans;
            cursor=0;
            shadowDirty=true;
            if(Count==0) return;
            Reserve(ref axes,data.Frames.Count,48);
            if(visible==null || visible.count<Count)
            {
                visible?.Release();
                edge?.Release();
                visible=new ComputeBuffer(Mathf.NextPowerOfTwo(Count),4,ComputeBufferType.Append);
                edge=new ComputeBuffer(visible.count,4,ComputeBufferType.Append);
            }
            axes.SetData(data.Frames);
            UploadBlocks(data);
            select.SetBuffer(0,"_Axes",axes);
            select.SetBuffer(0,"_Blocks",blocks);
            select.SetBuffer(0,"_View",visible);
            select.SetBuffer(0,"_Edge",edge);
            select.SetInt("_Count",Count);
            material.SetBuffer("_Axes",axes);
            material.SetBuffer("_Blocks",blocks);
            var props=new MaterialPropertyBlock();
            props.SetBuffer("_Selected",visible);
            draw.Clear();
            draw.DrawMeshInstancedIndirect(cube,0,material,0,visibleArgs,0,props);
            props.SetBuffer("_Selected",edge);
            draw.DrawMeshInstancedIndirect(cube,0,material,3,edgeArgs,0,props);
            if(regional!=null) return;
            // Above the group split only streets cast.
            int capacity=Math.Max(Slice,Rows+Spans);
            if(casters==null || casters.count<capacity)
            {
                casters?.Release();
                casters=new ComputeBuffer(Mathf.NextPowerOfTwo(capacity),4,ComputeBufferType.Append);
            }
            select.SetBuffer(casterKernel,"_Blocks",blocks);
            select.SetBuffer(casterKernel,"_Axes",axes);
            select.SetBuffer(casterKernel,"_Casters",casters);
            castProps.SetBuffer("_Selected",casters);
        }

        // High above the group tier, the 120 km slant cut covers a smaller
        // disc on the ground. Reserve 23 km for even the tallest mass
        // (18 km parcel cap times the terminal height multiplier).
        static float ExtraDrift(float altitude)
        {
            if(altitude<=HorizonPlan.GroupLimit) return 0;
            const float range=HorizonPlan.RowRange;
            float clearance=altitude-23000;
            return range-Mathf.Sqrt(Mathf.Max(0,range*range-clearance*clearance));
        }

        void Stream(PlanetFrame current,float altitude,float extra)
        {
            if(pending!=null)
            {
                // Keep a useful in-flight result during high speed travel.
                // Cancelling at the refresh threshold can starve the first load.
                if((loading.Origin-current.Origin).Length>loadingRadius-1200)
                    cancellation.Cancel();
                if(!pending.IsCompleted) return;
                var job=pending;
                pending=null;
                bool tokenCancelled=cancellation.IsCancellationRequested;
                cancellation.Dispose();
                cancellation=null;
                if(!job.IsCanceled)
                {
                    var data=job.GetAwaiter().GetResult();
                    if(!tokenCancelled) Upload(data);
                }
            }
            double drift=(basis.Origin-current.Origin).Length;
            bool cold=radius==0 || drift>radius-1200;
            if(regional!=null)
            {
                if(radius!=0 && drift<RegionalPlan.Margin*.45) return;
                loading=current;
                loadingRadius=RegionalPlan.Range+RegionalPlan.Margin;
                cancellation=new CancellationTokenSource();
                var stop=cancellation.Token;
                int previous=cold ? 0 : revision;
                pending=Task.Run(()=>regional.Build(current,previous,stop),stop);
                return;
            }
            // High-altitude entry skips two invisible startup cuts. Start
            // rebuilding groups above their first visible altitude on descent.
            bool streetsOnly=altitude>(rowsOnly ? 42000 : 46000);
            const int full=HorizonPlan.RowRange+HorizonPlan.Margin;
            if(radius==full && drift<3000+extra*.35f && (!rowsOnly || streetsOnly)) return;
            int next=streetsOnly ? full : cold ? 14000 : radius<40000 ? 42000 : full;
            loading=current;
            loadingRadius=next;
            cancellation=new CancellationTokenSource();
            var token=cancellation.Token;
            int source=next==full && !cold && (!rowsOnly || streetsOnly) && drift<60000 ? revision : 0;
            pending=Task.Run(()=>planner.Build(current,next,source,streetsOnly,token),token);
        }

        public void Prepare(PlanetFrame frame,bool individual,bool tinted,float residentDeck)
        {
            float altitude=camera.transform.position.y;
            if(altitude<=HorizonPlan.RowRange) Stream(frame,altitude,ExtraDrift(altitude));
            float drift=(float)(basis.Origin-frame.Origin).Length;
            Range=altitude<=HorizonPlan.RowRange ? Covered(altitude,drift,HorizonPlan.RowRange) : 0;
            outer.Stream(frame,altitude,0);
            outer.Range=outer.Covered(altitude,(float)(outer.basis.Origin-frame.Origin).Length,RegionalPlan.Range);
            float combined=Mathf.Max(Range,outer.Range);
            // Both cuts select the same whole street tile through a staggered
            // band. If either cache is still cold the other can stand alone.
            float cut=outer.Range>Range ? Range : -1;
            float beams=rowsOnly ? 0 : Mathf.Clamp(HorizonPlan.GroupRange+HorizonPlan.Margin-drift,0,
                Mathf.Min(Range,HorizonPlan.GroupRange));
            if(combined>0) PrepareAir();
            DrawCut(frame,individual,tinted,residentDeck,cut);
            outer.DrawCut(frame,individual,tinted,residentDeck,cut);
            Shader.SetGlobalFloat("_HorizonRange",combined);
            Shader.SetGlobalFloat("_HorizonDeck",beams);
            if(Range<=0) Shader.SetGlobalVector("_DistrictSun",Vector3.zero);
        }

        // Paths are rotationally symmetric about the local vertical and sun
        // plane. Turning the camera alone cannot invalidate their integrals.
        void PrepareAir()
        {
            Vector3 eye=camera.transform.position;
            Vector3 sun=Shader.GetGlobalVector("_AirSun"),energy=Shader.GetGlobalVector("_AirEnergy");
            if(paths.IsCreated() && eye.Equals(lastEye) && sun.Equals(lastSun) && energy.Equals(lastEnergy)) return;
            var previous=RenderTexture.active;
            try
            {
                material.SetVector("_CityEye",eye);
                Graphics.Blit(null,paths,material,2);
            }
            finally { RenderTexture.active=previous; }
            Shader.SetGlobalTexture("_CityPaths",paths);
            lastEye=eye;
            lastSun=sun;
            lastEnergy=energy;
        }

        float Covered(float altitude,float drift,float range)
        {
            float clearance=Mathf.Max(0,altitude-23000);
            float available=radius-drift-600;
            return Count==0 || available<=0 ? 0 : Mathf.Min(range,
                Mathf.Sqrt(available*available+clearance*clearance));
        }

        bool selectionValid;
        (Matrix4x4 basis,Vector3 eye,Vector4 ranges,float cut,float pixels,float deck) selection;

        void DrawCut(PlanetFrame frame,bool individual,bool tinted,float residentDeck,float cut)
        {
            if(Range<=0 || (regional!=null && cut<0)) { Hide(); return; }
            if(!attached)
            {
                camera.AddCommandBuffer(CameraEvent.BeforeForwardOpaque,draw);
                attached=true;
            }
            if(uses.Enabled!=tinted) uses.Toggle();
            var transform=ToWorld(frame,basis);
            SelectVisible(transform,individual,residentDeck,cut);
            if(regional==null) UpdateShadows(frame,transform);
        }

        void SelectVisible(Matrix4x4 transform,bool individual,float residentDeck,float cut)
        {
            // Keep both the append buffer and indirect count only for an
            // exact match of every SelectBlocks input. Shadows run separately.
            var eye=camera.transform.position;
            var ranges=new Vector4(individual ? (float)CityStream.DetailDistance : 0,
                HorizonPlan.GroupRange,Range,rowsOnly ? 0 : HorizonPlan.GroupReach);
            float pixels=.5f*camera.scaledPixelHeight*Mathf.Abs(camera.projectionMatrix.m11);
            var key=(transform,eye,ranges,cut,pixels,residentDeck);
            bool same=selectionValid && selection.Equals(key);
            GeometryUtility.CalculateFrustumPlanes(camera,planes);
            for(int i=0;i<6;i++)
            {
                Vector3 n=planes[i].normal;
                var equation=new Vector4(n.x,n.y,n.z,planes[i].distance);
                same &= equations[i].Equals(equation);
                equations[i]=equation;
            }
            if(same) return;
            selection=key;
            selectionValid=true;
            material.SetMatrix("_HorizonToWorld",transform);
            select.SetMatrix("_HorizonToWorld",transform);
            select.SetVectorArray("_Planes",equations);
            select.SetVector("_Eye",eye);
            select.SetVector("_LocalEye",transform.inverse.MultiplyPoint3x4(eye));
            float h=Mathf.Max(0,eye.y);
            select.SetFloat("_HorizonDistance",Mathf.Sqrt(h*(12742000+h)));
            select.SetVector("_Ranges",ranges);
            select.SetFloat("_StreetCut",cut);
            select.SetFloat("_PixelsPerRadian",pixels);
            select.SetFloat("_ResidentDeck",residentDeck);
            visible.SetCounterValue(0);
            edge.SetCounterValue(0);
            DispatchBlocks(0,Count);
            ComputeBuffer.CopyCount(visible,visibleArgs,4);
            ComputeBuffer.CopyCount(edge,edgeArgs,4);
        }

        void DispatchBlocks(int kernel,int count)
        {
            // D3D11 limits each axis to 65535 thread groups.
            const int width=32768;
            int groups=(count+63)/64;
            select.Dispatch(kernel,Math.Min(width,groups),(groups+width-1)/width,1);
        }

        static Matrix4x4 ToWorld(PlanetFrame frame,PlanetFrame source)
        {
            var transform=Matrix4x4.identity;
            transform.SetColumn(0,frame.ToLocalDirection(source.Right));
            transform.SetColumn(1,frame.ToLocalDirection(source.Up));
            transform.SetColumn(2,frame.ToLocalDirection(source.Forward));
            var origin=frame.ToLocal(source.Origin);
            transform.SetColumn(3,new Vector4(origin.x,origin.y,origin.z,1));
            return transform;
        }

        void UpdateShadows(PlanetFrame frame,Matrix4x4 transform)
        {
            var direction=frame.ToGlobalDirection(Shader.GetGlobalVector("_AirSun"));
            var sun=basis.ToLocalDirection(direction);
            float altitude=camera.transform.position.y;
            if(sun.y<=0)
            {
                cursor=0;
                Shader.SetGlobalVector("_DistrictSun",Vector3.zero);
                return;
            }
            if(cursor>0 && (!working.IsCreated() || (sun-castingSun).sqrMagnitude>.0001f)) cursor=0;
            if(cursor>0 || shadowDirty || !sunlight.IsCreated() ||
                (sun-previousSun).sqrMagnitude>1e-8f || Math.Abs(altitude-shadowAltitude)>1500)
            {
                cast.Clear();
                cast.SetRenderTarget(working);
                if(cursor==0)
                {
                    if(!working.IsCreated()) working.Create();
                    cast.ClearRenderTarget(false,true,Color.clear);
                    castingSun=sun;
                    castingAltitude=altitude;
                    castProps.SetVector("_CastSun",castingSun);
                    var eye=transform.inverse.MultiplyPoint3x4(camera.transform.position);
                    select.SetVector("_ShadowEye",eye);
                    sliceSize=rowsOnly || eye.y>HorizonPlan.GroupLimit ? Count : Slice;
                }
                int size=Math.Min(sliceSize,Count-cursor);
                select.SetInt("_SliceStart",cursor);
                casters.SetCounterValue(0);
                DispatchBlocks(casterKernel,size);
                ComputeBuffer.CopyCount(casters,shadowArgs,4);
                cast.DrawMeshInstancedIndirect(cube,0,material,1,shadowArgs,0,castProps);
                Graphics.ExecuteCommandBuffer(cast);
                cursor+=size;
                if(cursor==Count)
                {
                    (working,sunlight)=(sunlight,working);
                    shadowFrame=basis;
                    previousSun=castingSun;
                    shadowAltitude=castingAltitude;
                    cursor=0;
                    shadowDirty=false;
                }
            }
            // Never sample an unfinished atlas. The previous map stays
            // registered to its original streets across a floating rebase.
            if(!sunlight.IsCreated() || (shadowFrame.Origin-frame.Origin).Length>2*HorizonPlan.Margin+ExtraDrift(altitude) ||
                (shadowFrame.ToLocalDirection(direction)-previousSun).sqrMagnitude>.0001f)
            {
                Shader.SetGlobalVector("_DistrictSun",Vector3.zero);
                return;
            }
            Shader.SetGlobalVector("_DistrictSun",previousSun);
            Shader.SetGlobalMatrix("_DistrictFrame",ToWorld(frame,shadowFrame).inverse);
            Shader.SetGlobalTexture("_DistrictHeights",sunlight);
        }

        public void Hide()
        {
            selectionValid=false;
            if(attached) camera.RemoveCommandBuffer(CameraEvent.BeforeForwardOpaque,draw);
            attached=false;
        }

        public void Dispose()
        {
            Hide();
            outer?.Dispose();
            Shader.SetGlobalFloat("_HorizonRange",0);
            Shader.SetGlobalFloat("_HorizonDeck",0);
            Shader.SetGlobalTexture("_DistrictHeights",null);
            Shader.SetGlobalTexture("_CityPaths",null);
            cancellation?.Cancel();
            cancellation?.Dispose();
            draw.Release();
            cast.Release();
            axes?.Release();
            blocks?.Release();
            spare?.Release();
            incoming?.Release();
            runs?.Release();
            visible?.Release();
            edge?.Release();
            casters?.Release();
            visibleArgs.Release();
            edgeArgs.Release();
            shadowArgs?.Release();
            if(paths!=null) { paths.Release(); GroundSurface.Release(paths); }
            if(working!=null) { working.Release(); GroundSurface.Release(working); }
            if(sunlight!=null) { sunlight.Release(); GroundSurface.Release(sunlight); }
            GroundSurface.Release(select);
            GroundSurface.Release(material);
            GroundSurface.Release(cube);
        }
    }
}
