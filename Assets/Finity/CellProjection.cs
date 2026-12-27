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
        Vector3 radial, right, up, forward, camera;
        float altitude, limit, horizon, pixelScaleX, pixelScaleY, screenArea;
        bool near;

        public void Configure(OrbitPreviewController view, Vector4 projection, float nearClip, float aspectLimit)
        {
            radial = view.Normal.Float;
            right = view.Right.Float;
            up = view.Up.Float;
            forward = view.Forward.Float;
            camera = view.PositionMeters.Float;
            altitude = (float)view.AltitudeMeters;
            limit = aspectLimit;
            near = altitude < Radius*0.01f;
            horizon = 1.05f*Mathf.Sqrt(altitude*(2*Radius+altitude));
            float ty = projection.x, tx = ty*projection.y;
            pixelScaleX = 0.5f*projection.z/tx;
            pixelScaleY = 0.5f*projection.w/ty;
            screenArea = projection.z*projection.w;
            sides[0] = new Vector4(0,0,1,-nearClip);
            sides[1] = new Vector4(1,0,tx,0);
            sides[2] = new Vector4(-1,0,tx,0);
            sides[3] = new Vector4(0,1,ty,0);
            sides[4] = new Vector4(0,-1,ty,0);
            var r = View(radial);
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
                if (view.z+radius < -sides[0].w ||
                    Mathf.Abs(view.x) > view.z*sides[1].z+radius*Mathf.Sqrt(1+sides[1].z*sides[1].z) ||
                    Mathf.Abs(view.y) > view.z*sides[3].z+radius*Mathf.Sqrt(1+sides[3].z*sides[3].z)) return 0;
                for (int k=0;k<count;k++)
                {
                    var p = vertices[start+k];
                    var mid = (p + vertices[start+(k+1)%count])*0.5f;
                    polygon[2*k] = View((n+u*(d.x+d.z*p.x)+v*(d.y+d.z*p.y)).normalized*Radius-camera);
                    polygon[2*k+1] = View((n+u*(d.x+d.z*mid.x)+v*(d.y+d.z*mid.y)).normalized*Radius-camera);
                }
                count *= 2;
            }
            return ProjectedArea(count);
        }

        static float Side(Vector4 plane, Vector3 v) => plane.x*v.x + plane.y*v.y + plane.z*v.z + plane.w;

        float ProjectedArea(int count)
        {
            var src = polygon;
            var dst = scratch;
            for (int side=0;side<(near ? 5 : 6);side++)
            {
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

            double area = 0;
            float minX=float.MaxValue, minY=float.MaxValue, maxX=float.MinValue, maxY=float.MinValue;
            var last = src[count-1];
            float px = last.x/last.z, py = last.y/last.z;
            for (int i=0;i<count;i++)
            {
                var p = src[i];
                float x = p.x/p.z, y = p.y/p.z;
                minX = Mathf.Min(minX,x); minY = Mathf.Min(minY,y);
                maxX = Mathf.Max(maxX,x); maxY = Mathf.Max(maxY,y);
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
