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
        readonly ComputeShader select;
        readonly Material material;
        readonly BuildingUseView uses;
        readonly Mesh cube;
        readonly RenderTexture sunlight;
        readonly CommandBuffer draw=new CommandBuffer {name="Finity / city horizon"};
        readonly CommandBuffer cast=new CommandBuffer {name="Finity / district shadows"};
        readonly ComputeBuffer visibleArgs,shadowArgs;
        ComputeBuffer blocks,axes,visible,casters;
        readonly Plane[] planes=new Plane[6];
        readonly Vector4[] equations=new Vector4[6];
        CancellationTokenSource cancellation;
        Task<HorizonPlan.Snapshot> pending;
        PlanetFrame loading;
        PlanetFrame basis;
        Vector3 previousSun;
        bool shadowDirty;
        float shadowAltitude;
        int radius;
        bool attached;
        public int Count { get; private set; }
        public int Groups { get; private set; }
        public int Rows { get; private set; }
        public int Buildings { get; private set; }
        public int Decks { get; private set; }
        public int Spans { get; private set; }
        public float Range { get; private set; }
#if UNITY_EDITOR
        public int ReadVisibleCount()
        {
            if(!attached) return 0;
            var args=new uint[5];
            visibleArgs.GetData(args);
            return (int)args[1];
        }
#endif

        public CityHorizon(Camera camera,SphericalRoadNetwork world)
        {
            this.camera=camera;
            planner=new HorizonPlan(world.Cells,world.Administration.Result.Cities,world.Bridges.Arcs);
            select=UnityEngine.Object.Instantiate(Resources.Load<ComputeShader>("CityCull"));
            material=new Material(Shader.Find("Finity/CityHorizon")) {enableInstancing=true};
            uses=new BuildingUseView(material);
            cube=new Mesh {name="Horizon unit box"};
            var corners=new Vector3[8];
            for(int i=0;i<8;i++) corners[i]=new Vector3(i&1,(i>>1)&1,(i>>2)&1);
            cube.vertices=corners;
            cube.triangles=MassingPreview.Faces;
            visibleArgs=Args();
            shadowArgs=Args();
            sunlight=new RenderTexture(4096,4096,0,RenderTextureFormat.RFloat,RenderTextureReadWrite.Linear)
            {
                name="District sunlight",filterMode=FilterMode.Point,wrapMode=TextureWrapMode.Clamp
            };
        }

        static ComputeBuffer Args()
        {
            var args=new ComputeBuffer(1,5*sizeof(uint),ComputeBufferType.IndirectArguments);
            args.SetData(new uint[]{36,0,0,0,0});
            return args;
        }

        void Upload(HorizonPlan.Snapshot data)
        {
            radius=data.Radius;
            basis=data.Basis;
            Count=data.Blocks.Count;
            Rows=data.Rows;
            Groups=data.Batches;
            Buildings=data.Singles;
            Decks=data.Decks;
            Spans=data.Spans;
            shadowDirty=true;
            if(Count==0) return;
            if(axes==null || axes.count<data.Frames.Count)
            {
                axes?.Release();
                axes=new ComputeBuffer(Mathf.NextPowerOfTwo(data.Frames.Count),48);
            }
            if(blocks==null || blocks.count<Count)
            {
                blocks?.Release();
                visible?.Release();
                casters?.Release();
                int capacity=Mathf.NextPowerOfTwo(Count);
                blocks=new ComputeBuffer(capacity,24);
                visible=new ComputeBuffer(capacity,4,ComputeBufferType.Append);
                casters=new ComputeBuffer(capacity,4,ComputeBufferType.Append);
            }
            axes.SetData(data.Frames);
            blocks.SetData(data.Blocks);
            select.SetBuffer(0,"_Axes",axes);
            select.SetBuffer(0,"_Blocks",blocks);
            select.SetBuffer(0,"_View",visible);
            select.SetBuffer(0,"_Casters",casters);
            select.SetInt("_Count",Count);
            material.SetBuffer("_Axes",axes);
            material.SetBuffer("_Blocks",blocks);
            var props=new MaterialPropertyBlock();
            props.SetBuffer("_Selected",visible);
            draw.Clear();
            draw.DrawMeshInstancedIndirect(cube,0,material,0,visibleArgs,0,props);
            props.SetBuffer("_Selected",casters);
            cast.Clear();
            cast.SetRenderTarget(sunlight);
            cast.ClearRenderTarget(false,true,Color.clear);
            cast.DrawMeshInstancedIndirect(cube,0,material,1,shadowArgs,0,props);
        }

        void Stream(PlanetFrame current)
        {
            if(pending!=null)
            {
                if((loading.Origin-current.Origin).Length>HorizonPlan.Margin)
                    cancellation.Cancel();
                if(!pending.IsCompleted) return;
                var job=pending;
                pending=null;
                cancellation.Dispose();
                cancellation=null;
                if(!job.IsCanceled) Upload(job.GetAwaiter().GetResult());
            }
            double drift=(basis.Origin-current.Origin).Length;
            if(radius>=HorizonPlan.RowRange+HorizonPlan.Margin && drift<3000) return;
            int next=radius==0 || drift>HorizonPlan.Margin ? 14000 :
                radius<40000 ? 42000 : HorizonPlan.RowRange+HorizonPlan.Margin;
            loading=current;
            cancellation=new CancellationTokenSource();
            var token=cancellation.Token;
            pending=Task.Run(()=>planner.Build(current,next,token),token);
        }

        public void Prepare(PlanetFrame frame,bool individual,bool tinted,float residentDeck)
        {
            Stream(frame);
            float drift=(float)(basis.Origin-frame.Origin).Length;
            Range=Count==0 || drift>HorizonPlan.Margin ? 0 : Mathf.Min(HorizonPlan.RowRange,radius-drift-600);
            if(Range<=0) { Hide(); return; }
            if(!attached)
            {
                camera.AddCommandBuffer(CameraEvent.BeforeForwardOpaque,draw);
                attached=true;
            }
            if(uses.Enabled!=tinted) uses.Toggle();
            var transform=Matrix4x4.identity;
            transform.SetColumn(0,frame.ToLocalDirection(basis.Right));
            transform.SetColumn(1,frame.ToLocalDirection(basis.Up));
            transform.SetColumn(2,frame.ToLocalDirection(basis.Forward));
            var origin=frame.ToLocal(basis.Origin);
            transform.SetColumn(3,new Vector4(origin.x,origin.y,origin.z,1));
            material.SetMatrix("_HorizonToWorld",transform);
            select.SetMatrix("_HorizonToWorld",transform);
            GeometryUtility.CalculateFrustumPlanes(camera,planes);
            for(int i=0;i<6;i++)
            {
                Vector3 n=planes[i].normal;
                equations[i]=new Vector4(n.x,n.y,n.z,planes[i].distance);
            }
            select.SetVectorArray("_Planes",equations);
            select.SetVector("_Eye",camera.transform.position);
            select.SetVector("_Ranges",new Vector4(individual ? (float)CityStream.DetailDistance : 0,
                HorizonPlan.GroupRange,Range,0));
            select.SetFloat("_ResidentDeck",residentDeck);
            // The shadow atlas belongs to the snapshot, not the moving
            // tangent frame. A local rebase changes only the receiver matrix.
            var sun=basis.ToLocalDirection(frame.ToGlobalDirection(Shader.GetGlobalVector("_AirSun")));
            float altitude=camera.transform.position.y;
            bool refresh=sun.y>0 && (shadowDirty || !sunlight.IsCreated() ||
                (sun-previousSun).sqrMagnitude>1e-8f || Math.Abs(altitude-shadowAltitude)>1500);
            Shader.SetGlobalVector("_DistrictSun",sun);
            Shader.SetGlobalMatrix("_DistrictFrame",transform.inverse);
            select.SetInt("_Cast",refresh ? 1 : 0);
            visible.SetCounterValue(0);
            casters.SetCounterValue(0);
            select.Dispatch(0,(Count+63)/64,1,1);
            ComputeBuffer.CopyCount(visible,visibleArgs,4);
            Shader.SetGlobalFloat("_HorizonRange",Range);
            Shader.SetGlobalFloat("_HorizonDeck",Mathf.Min(Range,HorizonPlan.GroupRange));
            if(refresh)
            {
                previousSun=sun;
                shadowAltitude=altitude;
                shadowDirty=false;
                if(!sunlight.IsCreated()) sunlight.Create();
                ComputeBuffer.CopyCount(casters,shadowArgs,4);
                Graphics.ExecuteCommandBuffer(cast);
            }
            Shader.SetGlobalTexture("_DistrictHeights",sunlight);
        }

        public void Hide()
        {
            if(attached) camera.RemoveCommandBuffer(CameraEvent.BeforeForwardOpaque,draw);
            attached=false;
            Shader.SetGlobalFloat("_HorizonRange",0);
            Shader.SetGlobalFloat("_HorizonDeck",0);
            Shader.SetGlobalTexture("_DistrictHeights",null);
        }

        public void Dispose()
        {
            Hide();
            cancellation?.Cancel();
            cancellation?.Dispose();
            draw.Release();
            cast.Release();
            axes?.Release();
            blocks?.Release();
            visible?.Release();
            casters?.Release();
            visibleArgs.Release();
            shadowArgs.Release();
            sunlight.Release();
            GroundSurface.Release(sunlight);
            GroundSurface.Release(select);
            GroundSurface.Release(material);
            GroundSurface.Release(cube);
        }
    }
}
