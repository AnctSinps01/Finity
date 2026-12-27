using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

public static class LocalCellValidation
{
    const int Stride = 41, Seed = 20261114;
    static readonly BindingFlags Flags = BindingFlags.Instance | BindingFlags.NonPublic;
    static object Field(object instance, string name) => instance.GetType().GetField(name, Flags).GetValue(instance);
    static void Call(object instance, string method) => instance.GetType().GetMethod(method, Flags).Invoke(instance, null);
    static void Require(bool condition, string message) { if (!condition) throw new Exception(message); }
    static void Drain(IEnumerator coroutine) { while (coroutine.MoveNext()) if (coroutine.Current is IEnumerator inner) Drain(inner); }
    static Vector3 V(Vector4 v) => new Vector3(v.x, v.y, v.z);
    static uint Hash(uint x) { unchecked { x ^= x >> 16; x *= 0x7feb352d; x ^= x >> 15; x *= 0x846ca68b; return x ^ (x >> 16); } }
    static float Rand(uint path, uint level, uint child, uint slot)
    {
        unchecked
        {
            uint k = Hash(path ^ Hash(Seed));
            k = Hash(k ^ (level * 0x9e3779b9u) ^ (child * 0x85ebca6bu) ^ (slot * 0xc2b2ae35u));
            return ((k >> 9) + 0.5f) * (1f / 8388608f);
        }
    }
    static Vector3[] GenerateReference(List<Vector3> p, uint path, uint level)
    {
        float total = 0;
        for (int i = 1; i < p.Count - 1; i++) total += Vector3.Cross(p[i] - p[0], p[i + 1] - p[0]).magnitude;
        var sites = new Vector3[4];
        for (uint child = 0; child < 4; child++)
        {
            float choice = Rand(path, level, child, 0) * total;
            int triangle = p.Count - 2;
            for (int t = 1; t < p.Count - 1; t++)
            {
                float a = Vector3.Cross(p[t] - p[0], p[t + 1] - p[0]).magnitude;
                if (choice < a) { triangle = t; break; }
                choice -= a;
            }
            float u = Mathf.Clamp(Rand(path, level, child, 1), 0.0001f, 0.9999f);
            float v = Mathf.Clamp(Rand(path, level, child, 2), 0.0001f, 0.9999f);
            float r = Mathf.Sqrt(u);
            sites[child] = (p[0] * (1 - r) + p[triangle] * (r * (1 - v)) + p[triangle + 1] * (r * v)).normalized;
        }
        return sites;
    }
    static float MinSide(List<Vector3> polygon, Vector3 sample)
    {
        Vector3 centre = Vector3.zero;
        foreach (var v in polygon) centre += v;
        centre.Normalize();
        float min = 1;
        for (int i = 0; i < polygon.Count; i++)
        {
            Vector3 n = Vector3.Cross(polygon[i], polygon[(i + 1) % polygon.Count]);
            if (n.sqrMagnitude < 1e-18f) continue;
            n.Normalize(); if (Vector3.Dot(n, centre) < 0) n = -n;
            min = Mathf.Min(min, Vector3.Dot(n, sample));
        }
        return min;
    }
    static List<Vector3> Polygon(Vector4[] data, int offset, int count)
    {
        var p = new List<Vector3>(count);
        for (int i = 0; i < count; i++) p.Add(V(data[offset + i]));
        return p;
    }
    static Vector4[] Dispatch(ComputeShader shader, Vector2Int[] requests, ComputeBuffer ranges, ComputeBuffer vertices, int seed = Seed)
    {
        using (var input = new ComputeBuffer(requests.Length, 8))
        using (var output = new ComputeBuffer(requests.Length * Stride, 16))
        {
            int kernel = shader.FindKernel("Audit");
            input.SetData(requests);
            shader.SetBuffer(kernel, "_Requests", input); shader.SetBuffer(kernel, "_Results", output);
            shader.SetBuffer(kernel, "_CoarseCellRanges", ranges); shader.SetBuffer(kernel, "_CoarseCellVertices", vertices);
            shader.SetInt("_RequestCount", requests.Length); shader.SetInt("_LocalSeed", seed);
            shader.Dispatch(kernel, (requests.Length + 63) / 64, 1, 1);
            var result = new Vector4[requests.Length * Stride]; output.GetData(result); return result;
        }
    }
    public static void Run()
    {
        try
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var assembly = Assembly.Load("Assembly-CSharp");
            assembly.GetType("FinityDemo.OrbitPreviewBootstrap").GetMethod("CreatePreview", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, null);
            var cam = GameObject.Find("Orbit Camera").GetComponent<Camera>();
            var controller = cam.GetComponent(assembly.GetType("FinityDemo.OrbitPreviewController")); Call(controller, "Awake");
            var network = GameObject.Find("Finity Orbit Preview").GetComponent(assembly.GetType("FinityDemo.SphericalRoadNetwork"));
            var watch = System.Diagnostics.Stopwatch.StartNew();
            Drain((IEnumerator)network.GetType().GetMethod("Start", Flags).Invoke(network, null));
            watch.Stop();
            var sites = (ComputeBuffer)Field(network, "siteBuffer");
            var rangesData = (System.Collections.Generic.List<Vector2Int>)Field(network, "coarseCellRanges");
            var verticesData = (System.Collections.Generic.List<Vector4>)Field(network, "coarseCellVertices");
            using var ranges = new ComputeBuffer(rangesData.Count, 8);
            using var vertices = new ComputeBuffer(verticesData.Count, 16);
            ranges.SetData(rangesData);
            vertices.SetData(verticesData);
            Require(sites.count == 5376 && ranges.count == 4096, "Unexpected globally stored fine data");
            var rangeData = new Vector2Int[ranges.count]; ranges.GetData(rangeData);
            var vertexData = new Vector4[vertices.count]; vertices.GetData(vertexData);
            var shader = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/Finity/Validation/LocalAudit.compute");
            var requests = new Vector2Int[4096 * 4];
            for (int i = 0; i < requests.Length; i++) requests[i] = new Vector2Int(i / 4, i % 4);
            Vector4[] ordered = Dispatch(shader, requests, ranges, vertices);
            float worstContainment = 0, maxReferenceDelta = 0;
            for (int q = 0; q < requests.Length; q++)
            {
                int off = q * Stride;
                Require(ordered[off].w == 1, "GPU degenerate polygon/capacity failure at " + q);
                int count = (int)ordered[off].z; Require(count >= 3 && count <= 32, "Invalid child vertex count");
                var r = rangeData[q / 4];
                var coarse = Polygon(vertexData, r.x, r.y);
                var clipped = Polygon(ordered, off + 9, count);
                var first = GenerateReference(coarse, (uint)(q / 4), 3);
                var last = GenerateReference(clipped, (uint)q, 4);
                for (int i = 0; i < 8; i++)
                {
                    Vector3 v = V(ordered[off + 1 + i]);
                    Require(!float.IsNaN(v.x) && Mathf.Abs(v.magnitude - 1) < 0.00001f, "Non-unit or invalid GPU site");
                    worstContainment = Mathf.Min(worstContainment, MinSide(coarse, v));
                    if (i >= 4) worstContainment = Mathf.Min(worstContainment, MinSide(clipped, v));
                    maxReferenceDelta = Mathf.Max(maxReferenceDelta, Vector3.Distance(v, i < 4 ? first[i] : last[i - 4]));
                }
                foreach (var v in clipped) worstContainment = Mathf.Min(worstContainment, MinSide(coarse, v));
                for (int i = 0; i < count; i++)
                    worstContainment = Mathf.Min(worstContainment, MinSide(coarse, (clipped[i] + clipped[(i + 1) % count]).normalized));
                // Verify sites/vertices satisfy each new selected-child bisector.
                Vector3 chosen = V(ordered[off + 1 + q % 4]);
                for (int i = 0; i < 4; i++) if (i != q % 4)
                {
                    Vector3 n = (chosen - V(ordered[off + 1 + i])).normalized;
                    foreach (var v in clipped) worstContainment = Mathf.Min(worstContainment, Vector3.Dot(n, v));
                    for (int j = 0; j < 4; j++) worstContainment = Mathf.Min(worstContainment, Vector3.Dot(n, V(ordered[off + 5 + j])));
                }
                if (worstContainment < -0.00003f)
                {
                    Debug.Log($"[LocalDiagnostic] query={q} parent={q/4} child={q%4} worst={worstContainment:R}");
                    for (int k = 0; k < coarse.Count; k++) Debug.Log($"coarse[{k}]={coarse[k].x:R},{coarse[k].y:R},{coarse[k].z:R}");
                    for (int k = 0; k < count; k++) Debug.Log($"clipped[{k}]={clipped[k].x:R},{clipped[k].y:R},{clipped[k].z:R}");
                    for (int k = 0; k < 8; k++) Debug.Log($"site[{k}]={ordered[off+1+k].x:R},{ordered[off+1+k].y:R},{ordered[off+1+k].z:R}");
                    throw new Exception("First parent-domain failure captured");
                }
            }
            Debug.Log($"[LocalCellValidation] geometry requests={requests.Length} worstContainment={worstContainment:E6} maxCpuGpuSiteDelta={maxReferenceDelta:E6}");
            Require(worstContainment >= -0.00003f, "Generated site or arc escapes parent");
            Require(maxReferenceDelta < 0.00001f, "CPU/GPU local rules disagree");
            // Permute both dispatch order and thread-group locations; compare every bit of all outputs.
            var shuffled = new Vector2Int[requests.Length];
            for (int i = 0; i < shuffled.Length; i++) shuffled[i] = requests[(i * 4051 + 73) % requests.Length];
            var other = Dispatch(shader, shuffled, ranges, vertices);
            for (int q = 0; q < shuffled.Length; q++)
            {
                int expected = (shuffled[q].x * 4 + shuffled[q].y) * Stride;
                for (int i = 0; i < Stride; i++) Require(other[q * Stride + i].Equals(ordered[expected + i]), "Execution-order dependence");
            }
            // Execute a single isolated parent after unrelated work: no neighbour results provided.
            var single = Dispatch(shader, new[] { requests[9137] }, ranges, vertices);
            for (int i = 0; i < Stride; i++) Require(single[i].Equals(ordered[9137 * Stride + i]), "Standalone parent differs");
            // Changing an unrelated coarse polygon must not change the isolated parent's sites.
            Vector4 saved = vertexData[0]; vertexData[0] = new Vector4(0, 1, 0, 0); vertices.SetData(vertexData);
            var independent = Dispatch(shader, new[] { requests[9137] }, ranges, vertices);
            for (int i = 0; i < Stride; i++) Require(independent[i].Equals(single[i]), "Unrelated parent affects local result");
            vertexData[0] = saved; vertices.SetData(vertexData);
            var reseeded = Dispatch(shader, new[] { requests[9137] }, ranges, vertices, Seed + 1);
            Require(!reseeded[1].Equals(single[1]), "Seed does not affect local sites");
            string outputDir = Path.GetFullPath("Review"); Directory.CreateDirectory(outputDir);
            double[] altitudes = { 11467800, 637100, 63710 };
            var material = GameObject.Find("Planet Ray Proxy").GetComponent<Renderer>().sharedMaterial;
            for (int i = 0; i < altitudes.Length; i++)
            {
                cam.aspect = 1;
                ((FinityDemo.OrbitPreviewController)controller).SetAltitudeMeters(altitudes[i]); Save(cam, Path.Combine(outputDir, "local-" + i + ".png"));
            }
            controller.GetType().GetField("orbitRotation", Flags).SetValue(controller, Quaternion.Euler(89, 125, 10));
            Call(controller, "UpdateCamera"); Save(cam, Path.Combine(outputDir, "local-pole.png"));
            foreach (var message in ShaderUtil.GetShaderMessages(material.shader))
                if (message.severity.ToString() == "Error") throw new Exception(message.message);
            long siteBytes = (long)sites.count * sites.stride;
            Debug.Log($"[LocalCellValidation] OK coarseSites={sites.count} coarseParents={ranges.count} coarseVertices={vertices.count} siteBytes={siteBytes} fineSiteBufferBytes=0 constructionMs={watch.ElapsedMilliseconds}; ordered/shuffled/standalone/unrelated/seed checks passed; render images={outputDir}");
            EditorApplication.Exit(0);
        }
        catch (Exception e) { Debug.LogException(e); EditorApplication.Exit(1); }
    }
    static void Save(Camera cam, string path)
    {
        var target = new RenderTexture(1024, 1024, 24, RenderTextureFormat.ARGB32) { antiAliasing = 1 };
        var texture = new Texture2D(1024, 1024, TextureFormat.RGB24, false);
        var previous = RenderTexture.active;
        try
        {
            target.Create(); cam.targetTexture = target; cam.Render(); cam.Render();
            var watch = System.Diagnostics.Stopwatch.StartNew();
            cam.Render(); RenderTexture.active = target;
            texture.ReadPixels(new Rect(0, 0, 1024, 1024), 0, 0); texture.Apply(); watch.Stop();
            var pixels = texture.GetPixels32(); int invalid = 0, dark = 0;
            foreach (var p in pixels) { if (p.r > 200 && p.g < 40 && p.b > 200) invalid++; if (p.r < 128) dark++; }
            Require(invalid == 0 && dark > 0, "Render contains degenerate local cells or no roads");
            File.WriteAllBytes(path, texture.EncodeToPNG());
            Debug.Log($"[LocalCellValidation] render={Path.GetFileName(path)} dark={dark} invalid={invalid} renderReadbackMs={watch.ElapsedMilliseconds} (includes readback; not game FPS)");
        }
        finally { cam.targetTexture = null; RenderTexture.active = previous; UnityEngine.Object.DestroyImmediate(texture); UnityEngine.Object.DestroyImmediate(target); }
    }
}
