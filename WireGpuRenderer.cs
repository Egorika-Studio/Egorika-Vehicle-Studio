using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using System.Windows;
using System.Windows.Controls;
using SharpDX;
using SharpDX.Direct3D;
using SharpDX.Direct3D11;
using SharpDX.DXGI;
using Buffer = SharpDX.Direct3D11.Buffer;
using Device = SharpDX.Direct3D11.Device;

namespace SentinelViewer
{
    // Retained GPU triangles: camera changes update constants, not millions of
    // WPF edge vertices. The depth-only pass keeps rear edges hidden.
    sealed class WireGpuRenderer : IDisposable
    {
        Device device; VertexShader vs; PixelShader ps; GeometryShader gs; InputLayout layout; Buffer constants, vertices, indices, edgeIndices;
        RasterizerState faces, lines; DepthStencilState depthWrite, depthRead;
        Texture2D color, resolved, depth, staging; RenderTargetView target; DepthStencilView depthView;
        int width, height, count, edgeCount, samples;
        byte[] pixels; WriteableBitmap bitmap;
        struct SourcePart
        {
            internal MeshGeometry3D Mesh;
            internal Matrix3D Matrix;
        }
        SourcePart[] uploadedParts;
        internal int SceneUploads;
        sealed class EdgeKeyComparer : IEqualityComparer<long>
        {
            public bool Equals(long a, long b) { return a == b; }
            public int GetHashCode(long edge)
            {
                // Int64.GetHashCode XORs the two endpoints. Adjacent vertex IDs
                // then collapse into a handful of buckets (e.g. 2/3, 4/5, 6/7).
                unchecked { uint x = (uint)(edge >> 32) * 0x9E3779B1u + (uint)edge; x ^= x >> 16; x *= 0x85EBCA6Bu; x ^= x >> 13; return (int)x; }
            }
        }
        internal static readonly IEqualityComparer<long> EdgeKeys = new EdgeKeyComparer();
        internal string Failure;
        internal bool Initialize()
        {
            if (Environment.GetEnvironmentVariable("SENTINEL_WIRE_CPU") == "1") return false;
            try
            {
                device = new Device(DriverType.Hardware, DeviceCreationFlags.BgraSupport);
                var code = Compile("VS", "vs_4_0"); vs = new VertexShader(device, code); ps = new PixelShader(device, Compile("PS", "ps_4_0"));
                gs = new GeometryShader(device, Compile("GS", "gs_4_0"));
                layout = new InputLayout(device, code, new[] { new InputElement("POSITION", 0, Format.R32G32B32_Float, 0, 0) });
                constants = new Buffer(device, 128, ResourceUsage.Default, BindFlags.ConstantBuffer, CpuAccessFlags.None, ResourceOptionFlags.None, 0);
                faces = new RasterizerState(device, new RasterizerStateDescription { FillMode = FillMode.Solid, CullMode = CullMode.None, IsDepthClipEnabled = true, IsMultisampleEnabled = true });
                lines = new RasterizerState(device, new RasterizerStateDescription { FillMode = FillMode.Solid, CullMode = CullMode.None, IsDepthClipEnabled = true, IsMultisampleEnabled = true });
                depthWrite = new DepthStencilState(device, new DepthStencilStateDescription { IsDepthEnabled = true, DepthWriteMask = DepthWriteMask.All, DepthComparison = Comparison.LessEqual });
                depthRead = new DepthStencilState(device, new DepthStencilStateDescription { IsDepthEnabled = true, DepthWriteMask = DepthWriteMask.Zero, DepthComparison = Comparison.LessEqual });
                samples = device.CheckMultisampleQualityLevels(Format.B8G8R8A8_UNorm, 4) > 0 && device.CheckMultisampleQualityLevels(Format.D32_Float, 4) > 0 ? 4 : 1;
                return true;
            }
            catch (Exception ex) { Failure = ex.ToString(); Dispose(); return false; }
        }
        internal void SetScene(IEnumerable<GeometryModel3D> models)
        {
            var parts = models.Where(model => model.Geometry is MeshGeometry3D)
                .Select(model => new SourcePart { Mesh = (MeshGeometry3D)model.Geometry, Matrix = model.Transform.Value }).ToArray();
            // Frozen mesh identity + its actual transform define the upload, not
            // the shading-mode revision or temporary GeometryModel3D wrappers.
            if (uploadedParts != null && uploadedParts.Length == parts.Length &&
                parts.Select((part, i) => part.Mesh.IsFrozen && Object.ReferenceEquals(part.Mesh, uploadedParts[i].Mesh) && part.Matrix == uploadedParts[i].Matrix).All(same => same)) return;
            var points = new List<Vector3>(); var triangles = new List<int>();
            foreach (var part in parts)
            {
                // Snapshot collections once to keep WPF DependencyProperty reads
                // out of the vertex/index hot loops.
                var positions = part.Mesh.Positions.ToArray();
                var sourceIndices = part.Mesh.TriangleIndices.ToArray();
                var matrix = part.Matrix;
                int offset = points.Count;
                foreach (var point in positions) { var p = matrix.Transform(point); points.Add(new Vector3((float)p.X, (float)p.Y, (float)p.Z)); }
                for (int i = 0; i + 2 < sourceIndices.Length; i += 3)
                {
                    int a = sourceIndices[i], b = sourceIndices[i + 1], c = sourceIndices[i + 2];
                    if (a < 0 || b < 0 || c < 0 || Math.Max(a, Math.Max(b, c)) >= positions.Length) continue;
                    triangles.Add(a + offset); triangles.Add(b + offset); triangles.Add(c + offset);
                }
            }
            var welded = new Dictionary<Vector3, int>(); var ids = new int[points.Count];
            for (int i = 0; i < points.Count; i++) { int id; if (!welded.TryGetValue(points[i], out id)) welded[points[i]] = id = i; ids[i] = id; }
            var edges = new HashSet<long>(EdgeKeys);
            for (int i = 0; i < triangles.Count; i += 3) for (int j = 0; j < 3; j++)
            { int a = ids[triangles[i + j]], b = ids[triangles[i + (j + 1) % 3]]; if (a != b) edges.Add(((long)Math.Min(a, b) << 32) | (uint)Math.Max(a, b)); }
            var edgeList = new int[edges.Count * 2]; int edgeOffset = 0;
            foreach (long edge in edges) { edgeList[edgeOffset++] = (int)(edge >> 32); edgeList[edgeOffset++] = (int)(edge & 0xFFFFFFFF); }
            edgeCount = edgeList.Length;
            if (vertices != null) vertices.Dispose(); if (indices != null) indices.Dispose(); if (edgeIndices != null) edgeIndices.Dispose(); vertices = indices = edgeIndices = null; count = triangles.Count;
            if (count > 0) { vertices = Buffer.Create(device, BindFlags.VertexBuffer, points.ToArray()); indices = Buffer.Create(device, BindFlags.IndexBuffer, triangles.ToArray()); if (edgeCount > 0) edgeIndices = Buffer.Create(device, BindFlags.IndexBuffer, edgeList); }
            uploadedParts = parts; SceneUploads++;
        }
        void Size(int w, int h)
        {
            if (width == w && height == h) return;
            ReleaseTargets(); width = w; height = h;
            var desc = new Texture2DDescription { Width = w, Height = h, MipLevels = 1, ArraySize = 1, Format = Format.B8G8R8A8_UNorm, Usage = ResourceUsage.Default, BindFlags = BindFlags.RenderTarget, SampleDescription = new SampleDescription(samples, 0) };
            color = new Texture2D(device, desc); target = new RenderTargetView(device, color);
            desc.Format = Format.D32_Float; desc.BindFlags = BindFlags.DepthStencil; depth = new Texture2D(device, desc); depthView = new DepthStencilView(device, depth);
            desc.Format = Format.B8G8R8A8_UNorm; desc.BindFlags = BindFlags.None; desc.SampleDescription = new SampleDescription(1, 0);
            resolved = new Texture2D(device, desc); desc.Usage = ResourceUsage.Staging; desc.CpuAccessFlags = CpuAccessFlags.Read; staging = new Texture2D(device, desc);
            pixels = new byte[w * h * 4]; bitmap = new WriteableBitmap(w, h, 96, 96, PixelFormats.Pbgra32, null);
        }
        internal BitmapSource Render(ProjectionCamera camera, int w, int h)
        { return Render(camera, w, h, Colors.Black, 0, 1); }
        internal BitmapSource Render(ProjectionCamera camera, int w, int h, System.Windows.Media.Color ink, double fill, double lineWidth)
        {
            Size(w, h); var ctx = device.ImmediateContext;
            var forward = camera.LookDirection; forward.Normalize(); var right = Vector3D.CrossProduct(forward, camera.UpDirection); right.Normalize(); var up = Vector3D.CrossProduct(right, forward); up.Normalize();
            var ortho = camera as OrthographicCamera; float scale = (float)(ortho == null ? Math.Tan(((PerspectiveCamera)camera).FieldOfView * Math.PI / 360) : ortho.Width / 2);
            float near = (float)Math.Max(.0001, camera.NearPlaneDistance), far = (float)Math.Min(1000000, camera.FarPlaneDistance);
            if (Single.IsInfinity(far)) far = 1000000;
            var lineColor = new Vector4(ink.R / 255f, ink.G / 255f, ink.B / 255f, 1);
            var values = new[] { new Vector4(V(camera.Position), scale), new Vector4(V(forward), w / (float)h), new Vector4(V(right), near), new Vector4(V(up), far), new Vector4(ortho == null ? 0 : 1, 0, 0, 0), lineColor, lineColor * (float)fill, new Vector4(w, h, (float)lineWidth, 0) };
            ctx.OutputMerger.SetTargets(depthView, target); ctx.Rasterizer.SetViewport(0, 0, w, h);
            ctx.ClearRenderTargetView(target, new Color4(0, 0, 0, 0)); ctx.ClearDepthStencilView(depthView, DepthStencilClearFlags.Depth, 1, 0);
            if (count > 0)
            {
                ctx.InputAssembler.InputLayout = layout; ctx.InputAssembler.PrimitiveTopology = PrimitiveTopology.TriangleList;
                ctx.InputAssembler.SetVertexBuffers(0, new VertexBufferBinding(vertices, 12, 0)); ctx.InputAssembler.SetIndexBuffer(indices, Format.R32_UInt, 0);
                ctx.VertexShader.Set(vs); ctx.PixelShader.Set(ps); ctx.GeometryShader.Set(null); ctx.VertexShader.SetConstantBuffer(0, constants); ctx.PixelShader.SetConstantBuffer(0, constants); ctx.GeometryShader.SetConstantBuffer(0, constants);
                ctx.Rasterizer.State = faces; ctx.OutputMerger.SetDepthStencilState(depthWrite); ctx.UpdateSubresource(values, constants); ctx.DrawIndexed(count, 0, 0);
                if (edgeCount > 0 && lineWidth > 0)
                {
                    values[4].Y = 1; ctx.Rasterizer.State = lines; ctx.OutputMerger.SetDepthStencilState(depthRead); ctx.UpdateSubresource(values, constants);
                    ctx.GeometryShader.Set(gs); ctx.InputAssembler.PrimitiveTopology = PrimitiveTopology.LineList; ctx.InputAssembler.SetIndexBuffer(edgeIndices, Format.R32_UInt, 0); ctx.DrawIndexed(edgeCount, 0, 0);
                }
            }
            ctx.OutputMerger.SetTargets((RenderTargetView)null);
            if (samples > 1) ctx.ResolveSubresource(color, 0, resolved, 0, Format.B8G8R8A8_UNorm); else ctx.CopyResource(color, resolved);
            ctx.CopyResource(resolved, staging); var data = ctx.MapSubresource(staging, 0, MapMode.Read, SharpDX.Direct3D11.MapFlags.None);
            try { for (int y = 0; y < h; y++) Marshal.Copy(IntPtr.Add(data.DataPointer, y * data.RowPitch), pixels, y * w * 4, w * 4); }
            finally { ctx.UnmapSubresource(staging, 0); ctx.ClearState(); }
            bitmap.WritePixels(new System.Windows.Int32Rect(0, 0, w, h), pixels, w * 4, 0); return bitmap;
        }
        static Vector3 V(Vector3D p) { return new Vector3((float)p.X, (float)p.Y, (float)p.Z); }
        static Vector3 V(Point3D p) { return new Vector3((float)p.X, (float)p.Y, (float)p.Z); }
        void ReleaseTargets() { foreach (var item in new IDisposable[] { target, depthView, color, depth, resolved, staging }) if (item != null) item.Dispose(); target = null; depthView = null; color = depth = resolved = staging = null; width = height = 0; bitmap = null; pixels = null; }
        public void Dispose()
        {
            if (device != null) device.ImmediateContext.ClearState(); ReleaseTargets();
            foreach (var item in new IDisposable[] { vertices, indices, edgeIndices, constants, layout, vs, ps, gs, faces, lines, depthRead, depthWrite, device }) if (item != null) item.Dispose();
            vertices = indices = edgeIndices = constants = null; layout = null; vs = null; ps = null; gs = null; faces = lines = null; depthRead = depthWrite = null; device = null;
            uploadedParts = null;
        }
        [DllImport("d3dcompiler_47.dll", CallingConvention = CallingConvention.StdCall)] static extern int D3DCompile(byte[] source, IntPtr length, string name, IntPtr defines, IntPtr include, string entry, string target, uint flags, uint effectFlags, out IntPtr blob, out IntPtr errors);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate IntPtr BlobPointer(IntPtr self);
        static byte[] Bytes(IntPtr blob)
        { var table = Marshal.ReadIntPtr(blob); var ptr = (BlobPointer)Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(table, 3 * IntPtr.Size), typeof(BlobPointer)); var size = (BlobPointer)Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(table, 4 * IntPtr.Size), typeof(BlobPointer)); var result = new byte[size(blob).ToInt32()]; Marshal.Copy(ptr(blob), result, 0, result.Length); return result; }
        static byte[] Compile(string entry, string target)
        {
            var source = System.Text.Encoding.UTF8.GetBytes(Shader); IntPtr code, error;
            int hr = D3DCompile(source, (IntPtr)source.Length, "vehicle-wireframe", IntPtr.Zero, IntPtr.Zero, entry, target, 1 << 15, 0, out code, out error);
            try { if (hr < 0) throw new InvalidOperationException(error == IntPtr.Zero ? "Wire shader compilation failed." : System.Text.Encoding.UTF8.GetString(Bytes(error))); return Bytes(code); }
            finally { if (code != IntPtr.Zero) Marshal.Release(code); if (error != IntPtr.Zero) Marshal.Release(error); }
        }
        const string Shader = @"
cbuffer C : register(b0) { float4 eyeScale, forwardAspect, rightNear, upFar, mode, lineColor, fillColor, screen; }
struct P { float4 pos:SV_POSITION; };
P VS(float3 position:POSITION) {
 float3 p=position-eyeScale.xyz; float z=dot(p,forwardAspect.xyz); float n=rightNear.w,f=upFar.w;
 P o;
 if(mode.x>0.5) o.pos=float4(dot(p,rightNear.xyz)/eyeScale.w,dot(p,upFar.xyz)*forwardAspect.w/eyeScale.w,(z*(1-mode.y*0.00002)-n)/(f-n),1);
 else o.pos=float4(dot(p,rightNear.xyz)/eyeScale.w,dot(p,upFar.xyz)*forwardAspect.w/eyeScale.w,z*f/(f-n)-n*f/(f-n)-mode.y*0.0000002*z,z);
 return o;
}
[maxvertexcount(4)] void GS(line P input[2], inout TriangleStream<P> output) {
 P a=input[0],b=input[1];
 if(a.pos.z<0 && b.pos.z<0) return;
 if(a.pos.z<0) a.pos=lerp(a.pos,b.pos,-a.pos.z/(b.pos.z-a.pos.z));
 if(b.pos.z<0) b.pos=lerp(b.pos,a.pos,-b.pos.z/(a.pos.z-b.pos.z));
 if(a.pos.w<=0 || b.pos.w<=0) return;
 float2 d=(b.pos.xy/b.pos.w-a.pos.xy/a.pos.w)*screen.xy;
 if(dot(d,d)<0.000001) return;
 float2 offset=normalize(float2(-d.y,d.x))*screen.z/screen.xy;
 P o; o.pos=a.pos; o.pos.xy+=offset*a.pos.w; output.Append(o);
 o.pos=a.pos; o.pos.xy-=offset*a.pos.w; output.Append(o);
 o.pos=b.pos; o.pos.xy+=offset*b.pos.w; output.Append(o);
 o.pos=b.pos; o.pos.xy-=offset*b.pos.w; output.Append(o); output.RestartStrip();
}
float4 PS(P p):SV_TARGET { return mode.y>0.5?lineColor:fillColor; }
";
    }

    sealed class GpuWireLayer : IDisposable
    {
        internal readonly Image Image = new Image { IsHitTestVisible = false, Stretch = Stretch.Fill, Visibility = Visibility.Collapsed };
        WireGpuRenderer renderer; bool failed, pending, subscribed;
        Task<Tuple<WireGpuRenderer, bool>> warming;
        IEnumerable<GeometryModel3D> models; int version = -1, uploaded = -1, width, height; ProjectionCamera camera;
        internal double LastFrameMilliseconds; internal int Frames;
        internal string Failure;
        internal void Warm()
        {
            if (failed || renderer != null || warming != null || Environment.GetEnvironmentVariable("SENTINEL_WIRE_CPU") == "1") return;
            // Only native D3D resources are prepared here. WPF bitmap/visual
            // creation and all immediate-context rendering remain on the UI thread.
            warming = Task.Run(() => { var candidate = new WireGpuRenderer(); return Tuple.Create(candidate, candidate.Initialize()); });
        }
        internal bool Ensure()
        {
            if (failed) return false;
            if (renderer != null) return true;
            if (Environment.GetEnvironmentVariable("SENTINEL_WIRE_CPU") == "1") return false;
            Warm();
            try
            {
                var ready = warming.GetAwaiter().GetResult(); warming = null; uploaded = -1;
                if (ready.Item2) { renderer = ready.Item1; return true; }
                Failure = ready.Item1.Failure; ready.Item1.Dispose();
            }
            catch (Exception ex) { Failure = ex.ToString(); warming = null; }
            failed = true; return false;
        }
        internal void Update(IEnumerable<GeometryModel3D> scene, int revision, ProjectionCamera view, double w, double h, bool active)
        {
            if (!active || w <= 0 || h <= 0 || !Ensure()) { Image.Visibility = Visibility.Collapsed; pending = false; return; }
            models = scene; version = revision; camera = view;
            var dpi = VisualTreeHelper.GetDpi(Image);
            double factor = Math.Min(1, 4096 / Math.Max(w * dpi.DpiScaleX, h * dpi.DpiScaleY));
            width = Math.Max(1, (int)Math.Ceiling(w * dpi.DpiScaleX * factor)); height = Math.Max(1, (int)Math.Ceiling(h * dpi.DpiScaleY * factor));
            pending = true;
            if (!subscribed) { CompositionTarget.Rendering += Render; subscribed = true; }
        }
        void Render(object sender, EventArgs e)
        {
            if (subscribed) { CompositionTarget.Rendering -= Render; subscribed = false; }
            if (!pending || renderer == null) return; pending = false;
            try
            {
                var watch = System.Diagnostics.Stopwatch.StartNew();
                if (uploaded != version) { renderer.SetScene(models); uploaded = version; }
                Image.Source = renderer.Render(camera, width, height); Image.Visibility = Visibility.Visible;
                LastFrameMilliseconds = watch.Elapsed.TotalMilliseconds; Frames++;
            }
            catch (Exception ex) { Failure = ex.ToString(); failed = true; Image.Visibility = Visibility.Collapsed; Image.Source = null; renderer.Dispose(); renderer = null; if (Failed != null) Failed(); }
        }
        internal Action Failed;
        public void Dispose()
        {
            if (subscribed) CompositionTarget.Rendering -= Render; subscribed = false; pending = false;
            if (renderer != null) renderer.Dispose(); renderer = null; uploaded = -1; Image.Source = null;
            var abandoned = warming; warming = null;
            if (abandoned != null) abandoned.ContinueWith(done => { if (done.Status == TaskStatus.RanToCompletion) done.Result.Item1.Dispose(); }, TaskScheduler.Default);
        }
    }
}
