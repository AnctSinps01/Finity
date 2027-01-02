using UnityEngine;

namespace FinityDemo
{
    // LOD only. All shape construction lives in CellSubdivision.
    internal sealed class CellProjection
    {
        const float Radius = (float)PlanetDetail.EarthRadiusMeters;
        const int MaxPoints = CellSubdivision.Capacity * 2 + 8;
        readonly Vector3[] polygon = new Vector3[MaxPoints], scratch = new Vector3[MaxPoints];
        readonly Vector4[] sides = new Vector4[6];
        // The chart polygon is immutable until its adaptive slot is reused.
        // Cache the spherical corners and edge midpoints for orbital cameras.
        readonly Vector3[][] rings;
        readonly bool[] ready;
        float sideX, sideY;
        Vector3 radial, right, up, forward, camera;
        float altitude, limit, horizon, pixelScaleX, pixelScaleY, screenArea;
        bool near;

        public CellProjection(int capacity)
        {
            rings = new Vector3[capacity][];
            ready = new bool[capacity];
        }

        public void Invalidate(int index) => ready[index] = false;

        public void Configure(OrbitPreviewController view, Vector4 projection, float nearClip, float aspectLimit,
            float roofAllowance=0)
        {
            radial = view.Normal.Float;
            right = view.Right.Float;
            up = view.Up.Float;
            forward = view.Forward.Float;
            camera = view.PositionMeters.Float;
            altitude = (float)view.AltitudeMeters;
            limit = aspectLimit;
            near = altitude < Radius*0.01f;
            // A camera below the rock datum has no tangent to the surface.
            // Keep the real signed altitude for clipping and projection.
            horizon = altitude>0 ? 1.05f*Mathf.Sqrt(altitude*(2*Radius+altitude)) : 0;
            float ty = projection.x, tx = ty*projection.y;
            sideX = Mathf.Sqrt(1+tx*tx);
            sideY = Mathf.Sqrt(1+ty*ty);
            pixelScaleX = 0.5f*projection.z/tx;
            pixelScaleY = 0.5f*projection.w/ty;
            screenArea = projection.z*projection.w;
            sides[0] = new Vector4(0,0,1,-nearClip);
            sides[1] = new Vector4(1,0,tx,0);
            sides[2] = new Vector4(-1,0,tx,0);
            sides[3] = new Vector4(0,1,ty,0);
            sides[4] = new Vector4(0,-1,ty,0);
            var r = View(radial);
            // A raised roof can enter the bottom or side of an oblique view
            // while its footprint on the rock sphere is still out of frame.
            for(int i=1;i<=4;i++)
                sides[i].w=roofAllowance*Mathf.Max(0,Side(sides[i],r));
            sides[5] = new Vector4(r.x,r.y,r.z,altitude*(1+Radius/(Radius+altitude)));
        }

        Vector3 View(Vector3 v) => new Vector3(Vector3.Dot(v,right),Vector3.Dot(v,up),Vector3.Dot(v,forward));

        public float Area(in AdaptiveCellNode node, Vector2 low, Vector2[] vertices, int start,
            Vector4[] frames, Vector4[] charts)
        {
            int root = (int)node.coarse;
            var d = node.domain;
            float cosine = charts[2*root+1].x;
            // A normalized gnomonic ray is at most |q| from the chart axis.
            // Cull whole root charts by chord distance before any polygon work.
            if (near)
            {
                float reach = horizon/Radius + Mathf.Abs(d.x)+Mathf.Abs(d.y)+1.415f*d.z;
                if (cosine < 0.25f || 2*(1-cosine) > reach*reach+1e-6f) return 0;
            }
            Vector3 u = frames[root*3], v = frames[root*3+1], n = frames[root*3+2];
            int count = (int)node.count;
            if (near)
            {
                var q = charts[2*root];
                float x = (d.x-q.x) + (low.x-q.z), y = (d.y-q.y) + (low.y-q.w);
                float bound = 4*Radius*d.z/(cosine*cosine);
                float range = (horizon+bound)/(Radius*cosine*cosine);
                if (x*x+y*y > range*range*1.0001f) return 0;
                // Project into the nadir tangent plane before subtracting eye height.
                float du = Vector3.Dot(u,radial), dv = Vector3.Dot(v,radial);
                var a = u-radial*du;
                var b = v-radial*dv;
                var va = View(a);
                var vb = View(b);
                var eye = View(radial)*altitude;
                for (int k=0;k<count;k++)
                {
                    var p = vertices[start+k];
                    float px = x + d.z*p.x, py = y + d.z*p.y;
                    float distance = Radius/Mathf.Max(0.01f,1/cosine+du*px+dv*py);
                    float sx = px*distance, sy = py*distance;
                    polygon[k] = new Vector3(va.x*sx+vb.x*sy-eye.x,va.y*sx+vb.y*sy-eye.y,va.z*sx+vb.z*sy-eye.z);
                }
            }
            else
            {
                float cap = 1.414214f*d.z;
                if (cosine + Mathf.Abs(d.x)+Mathf.Abs(d.y)+cap < Radius/(Radius+altitude)) return 0;
                var center = (n + u*d.x + v*d.y).normalized;
                if (Vector3.Dot(radial,center)+cap < Radius/(Radius+altitude)) return 0;
                var view = View(center*Radius-camera);
                float radius = cap*Radius;
                float dx = view.z*sides[1].z-Mathf.Abs(view.x);
                float dy = view.z*sides[3].z-Mathf.Abs(view.y);
                if (view.z+radius < -sides[0].w ||
                    dx+Mathf.Max(sides[1].w,sides[2].w) < -radius*sideX ||
                    dy+Mathf.Max(sides[3].w,sides[4].w) < -radius*sideY) return 0;
                int slot = start/PlanetDetail.PolygonCapacity;
                var ring = rings[slot];
                if (!ready[slot])
                {
                    if (ring == null || ring.Length < 2*count)
                        rings[slot] = ring = new Vector3[Mathf.NextPowerOfTwo(2*count)];
                    for (int k=0;k<count;k++)
                    {
                        var p = vertices[start+k];
                        var mid = (p + vertices[start+(k+1)%count])*0.5f;
                        ring[2*k] = (n+u*(d.x+d.z*p.x)+v*(d.y+d.z*p.y)).normalized*Radius;
                        ring[2*k+1] = (n+u*(d.x+d.z*mid.x)+v*(d.y+d.z*mid.y)).normalized*Radius;
                    }
                    ready[slot] = true;
                }
                count *= 2;
                for (int k=0;k<count;k++) polygon[k] = View(ring[k]-camera);
                // Clip only against planes touched by the bounding sphere.
                // Roof allowance can only move the four side planes outwards.
                float margin = radius+8;
                int mask=0;
                if(view.z-margin<=-sides[0].w) mask|=1;
                if(dx<=margin*sideX) mask|=6;
                if(dy<=margin*sideY) mask|=24;
                if(Side(sides[5],view)<=margin) mask|=32;
                return mask==0 ? Measure(polygon,count) : ProjectedArea(count,mask);
            }
            return ProjectedArea(count,31);
        }

        static float Side(Vector4 plane, Vector3 v) => plane.x*v.x + plane.y*v.y + plane.z*v.z + plane.w;

        float ProjectedArea(int count,int mask)
        {
            var src = polygon;
            var dst = scratch;
            for (int side=0;mask!=0;side++,mask>>=1)
            {
                if((mask&1)==0) continue;
                var plane = sides[side];
                var a = src[count-1];
                float sa = Side(plane,a);
                int written = 0;
                for (int i=0;i<count;i++)
                {
                    var b = src[i];
                    float sb = Side(plane,b);
                    if (written+2 > MaxPoints) return screenArea;
                    if ((sa>=0)!=(sb>=0)) dst[written++] = a+(b-a)*(sa/(sa-sb));
                    if (sb>=0) dst[written++] = b;
                    a = b;
                    sa = sb;
                }
                if (written<3) return 0;
                count = written;
                var swap = src; src = dst; dst = swap;
            }

            return Measure(src,count);
        }

        float Measure(Vector3[] src, int count)
        {
            double area = 0;
            float minX=float.MaxValue, minY=float.MaxValue, maxX=float.MinValue, maxY=float.MinValue;
            var last = src[count-1];
            float px = last.x/last.z, py = last.y/last.z;
            for (int i=0;i<count;i++)
            {
                var p = src[i];
                float x = p.x/p.z, y = p.y/p.z;
                if(x<minX) minX=x;
                if(y<minY) minY=y;
                if(x>maxX) maxX=x;
                if(y>maxY) maxY=y;
                area += (double)px*y-(double)x*py;
                px = x; py = y;
            }
            float pixels = Mathf.Abs((float)area)*0.525f*pixelScaleX*pixelScaleY;
            if (limit<=0) return pixels;
            float span = Mathf.Max((maxX-minX)*pixelScaleX,(maxY-minY)*pixelScaleY);
            return Mathf.Max(pixels,span*span/limit);
        }
    }
}
