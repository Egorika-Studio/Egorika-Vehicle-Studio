using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using SharpDX;
using SharpDX.Direct3D;
using SharpDX.Direct3D11;
using SharpDX.DXGI;
using Device = SharpDX.Direct3D11.Device;
using Buffer = SharpDX.Direct3D11.Buffer;

namespace SentinelViewer
{
    static class WheelGpuRenderer
    {
        [StructLayout(LayoutKind.Sequential)] struct Vertex { internal Vector3 Position, Normal; internal Vector4 Tangent; internal Vector2 Uv; }
        sealed class Draw : IDisposable
        {
            internal Buffer Vertices, Indices; internal int Count; internal ShaderResourceView Diffuse, Normal, Specular; internal bool Alpha; internal float Reflection;
            public void Dispose() { Vertices.Dispose(); Indices.Dispose(); Diffuse.Dispose(); Normal.Dispose(); Specular.Dispose(); }
        }
        sealed class Scene
        {
            internal readonly List<Draw> Draws = new List<Draw>();
            ~Scene() { foreach (var draw in Draws) draw.Dispose(); }
        }
        static readonly object gate = new object();
        static readonly ConditionalWeakTable<WheelRasterScene, Scene> scenes = new ConditionalWeakTable<WheelRasterScene, Scene>();
        static Device device; static VertexShader vs; static PixelShader ps; static InputLayout layout; static Buffer constants; static SamplerState sampler; static RasterizerState rasterizer; static DepthStencilState depthState, alphaDepth; static BlendState blend;
        static bool failed; internal static string Backend = "not initialized", Failure;
        [DllImport("d3dcompiler_47.dll", CallingConvention = CallingConvention.StdCall)] static extern int D3DCompile(byte[] source, IntPtr length, string name, IntPtr defines, IntPtr include, string entry, string target, uint flags, uint effectFlags, out IntPtr blob, out IntPtr errors);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate IntPtr BlobPointer(IntPtr self);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate IntPtr BlobSize(IntPtr self);
        static byte[] Bytes(IntPtr blob)
        { var table = Marshal.ReadIntPtr(blob); var ptr = (BlobPointer)Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(table, 3 * IntPtr.Size), typeof(BlobPointer)); var size = (BlobSize)Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(table, 4 * IntPtr.Size), typeof(BlobSize)); var result = new byte[size(blob).ToInt32()]; Marshal.Copy(ptr(blob), result, 0, result.Length); return result; }
        static byte[] Compile(string entry, string profile)
        {
            var source = System.Text.Encoding.UTF8.GetBytes(Shader); IntPtr code, error; int result = D3DCompile(source, (IntPtr)source.Length, "wheel-preview", IntPtr.Zero, IntPtr.Zero, entry, profile, 1 << 15, 0, out code, out error);
            try { if (result < 0) throw new InvalidOperationException(error == IntPtr.Zero ? "Wheel shader compilation failed." : System.Text.Encoding.UTF8.GetString(Bytes(error))); return Bytes(code); }
            finally { if (code != IntPtr.Zero) Marshal.Release(code); if (error != IntPtr.Zero) Marshal.Release(error); }
        }
        static Vector3 V(Vector3D value) { return new Vector3((float)value.X, (float)value.Y, (float)value.Z); }
        static Vector3 V(Point3D value) { return new Vector3((float)value.X, (float)value.Y, (float)value.Z); }
        static void Initialize()
        {
            if (device != null) return;
            try { device = new Device(DriverType.Hardware, DeviceCreationFlags.BgraSupport); Backend = "Direct3D11 hardware"; }
            catch { device = new Device(DriverType.Warp, DeviceCreationFlags.BgraSupport); Backend = "Direct3D11 WARP"; }
            var vcode = Compile("VS", "vs_4_0"); vs = new VertexShader(device, vcode); ps = new PixelShader(device, Compile("PS", "ps_4_0"));
            layout = new InputLayout(device, vcode, new[] { new InputElement("POSITION", 0, Format.R32G32B32_Float, 0, 0), new InputElement("NORMAL", 0, Format.R32G32B32_Float, 12, 0), new InputElement("TANGENT", 0, Format.R32G32B32A32_Float, 24, 0), new InputElement("TEXCOORD", 0, Format.R32G32_Float, 40, 0) });
            constants = new Buffer(device, 96, ResourceUsage.Default, BindFlags.ConstantBuffer, CpuAccessFlags.None, ResourceOptionFlags.None, 0);
            sampler = new SamplerState(device, new SamplerStateDescription { Filter = Filter.MinMagMipLinear, AddressU = TextureAddressMode.Wrap, AddressV = TextureAddressMode.Wrap, AddressW = TextureAddressMode.Wrap, ComparisonFunction = Comparison.Never, MaximumLod = float.MaxValue });
            rasterizer = new RasterizerState(device, new RasterizerStateDescription { FillMode = FillMode.Solid, CullMode = CullMode.Back, IsFrontCounterClockwise = true, IsDepthClipEnabled = true });
            depthState = new DepthStencilState(device, new DepthStencilStateDescription { IsDepthEnabled = true, DepthWriteMask = DepthWriteMask.All, DepthComparison = Comparison.Less });
            alphaDepth = new DepthStencilState(device, new DepthStencilStateDescription { IsDepthEnabled = true, DepthWriteMask = DepthWriteMask.Zero, DepthComparison = Comparison.Less });
            var blending = new BlendStateDescription(); blending.RenderTarget[0] = new RenderTargetBlendDescription { IsBlendEnabled = true, SourceBlend = BlendOption.SourceAlpha, DestinationBlend = BlendOption.InverseSourceAlpha, BlendOperation = BlendOperation.Add, SourceAlphaBlend = BlendOption.One, DestinationAlphaBlend = BlendOption.InverseSourceAlpha, AlphaBlendOperation = BlendOperation.Add, RenderTargetWriteMask = ColorWriteMaskFlags.All }; blend = new BlendState(device, blending);
        }
        static ShaderResourceView Texture(WheelImage image, byte r, byte g, byte b)
        {
            if (image == null) image = new WheelImage(1, 1, new byte[] { b, g, r, 255 });
            using (var stream = DataStream.Create(image.Pixels, true, false))
            using (var texture = new Texture2D(device, new Texture2DDescription { Width = image.Width, Height = image.Height, MipLevels = 1, ArraySize = 1, Format = Format.B8G8R8A8_UNorm, Usage = ResourceUsage.Immutable, BindFlags = BindFlags.ShaderResource, SampleDescription = new SampleDescription(1, 0) }, new DataRectangle(stream.DataPointer, image.Width * 4))) return new ShaderResourceView(device, texture);
        }
        static Scene Upload(WheelRasterScene scene)
        {
            var result = new Scene();
            foreach (var part in scene.Parts)
            {
                var tangent = new Vector3[part.Positions.Length]; var bitangent = new Vector3[tangent.Length];
                if (part.Tangents == null) for (int i = 0; i + 2 < part.Indices.Length; i += 3)
                {
                    int a = part.Indices[i], b = part.Indices[i + 1], c = part.Indices[i + 2]; if (part.Uv.Length <= Math.Max(a, Math.Max(b, c))) continue;
                    var e1 = V(part.Positions[b]) - V(part.Positions[a]); var e2 = V(part.Positions[c]) - V(part.Positions[a]); var d1 = part.Uv[b] - part.Uv[a]; var d2 = part.Uv[c] - part.Uv[a]; double det = d1.X * d2.Y - d1.Y * d2.X;
                    if (Math.Abs(det) < 1e-12) continue; var t = (e1 * (float)d2.Y - e2 * (float)d1.Y) / (float)det; var bt = (e2 * (float)d1.X - e1 * (float)d2.X) / (float)det;
                    foreach (int index in new[] { a, b, c }) { tangent[index] += t; bitangent[index] += bt; }
                }
                var vertices = Enumerable.Range(0, part.Positions.Length).Select(i =>
                {
                    var n = part.Normals.Length > i ? V(part.Normals[i]) : Vector3.UnitX; var t = part.Tangents != null && part.Tangents.Length > i ? V(part.Tangents[i]) : tangent[i]; if (t.LengthSquared() < 1e-12) t = Vector3.UnitY;
                    float sign = part.TangentSigns != null && part.TangentSigns.Length > i ? (float)part.TangentSigns[i] : Vector3.Dot(Vector3.Cross(n, t), bitangent[i]) < 0 ? -1 : 1; var uv = part.Uv.Length > i ? part.Uv[i] : new System.Windows.Point();
                    return new Vertex { Position = V(part.Positions[i]), Normal = n, Tangent = new Vector4(t, sign), Uv = new Vector2((float)uv.X, (float)uv.Y) };
                }).ToArray();
                var maps = part.Surface;
                result.Draws.Add(new Draw { Vertices = Buffer.Create(device, BindFlags.VertexBuffer, vertices), Indices = Buffer.Create(device, BindFlags.IndexBuffer, part.Indices), Count = part.Indices.Length,
                    Diffuse = Texture(part.Diffuse, part.Color.R, part.Color.G, part.Color.B), Normal = Texture(maps == null ? null : maps.Normal, 128, 128, 255), Specular = Texture(maps == null ? null : maps.Specular, 97, 153, 0), Alpha = part.Alpha, Reflection = (float)(maps == null ? 0.45 : maps.Reflectivity) });
            }
            return result;
        }
        internal static bool TryRender(WheelRasterScene scene, Point3D eye, Vector3D look, Vector3D up, double fov, int width, int height, bool normals, bool specular, bool transparent, out BitmapSource bitmap)
        {
            bitmap = null; if (failed || Environment.GetEnvironmentVariable("SENTINEL_WHEEL_CPU") == "1") return false;
            lock (gate) try
            {
                Initialize(); var gpu = scenes.GetValue(scene, Upload); var ctx = device.ImmediateContext; var forward = V(look); forward.Normalize(); var right = Vector3.Cross(forward, V(up)); right.Normalize(); var top = Vector3.Cross(right, forward); top.Normalize();
                var desc = new Texture2DDescription { Width = width, Height = height, MipLevels = 1, ArraySize = 1, Format = Format.B8G8R8A8_UNorm, Usage = ResourceUsage.Default, BindFlags = BindFlags.RenderTarget, SampleDescription = new SampleDescription(1, 0) };
                using (var color = new Texture2D(device, desc)) using (var target = new RenderTargetView(device, color))
                {
                    desc.Format = Format.D32_Float; desc.BindFlags = BindFlags.DepthStencil;
                    using (var depth = new Texture2D(device, desc)) using (var depthView = new DepthStencilView(device, depth))
                    {
                        ctx.OutputMerger.SetTargets(depthView, target); ctx.OutputMerger.SetBlendState(blend); ctx.Rasterizer.State = rasterizer; ctx.Rasterizer.SetViewport(0, 0, width, height);
                        ctx.ClearRenderTargetView(target, transparent ? new Color4(0, 0, 0, 0) : new Color4(38 / 255f, 38 / 255f, 38 / 255f, 1)); ctx.ClearDepthStencilView(depthView, DepthStencilClearFlags.Depth, 1, 0);
                        ctx.InputAssembler.InputLayout = layout; ctx.InputAssembler.PrimitiveTopology = PrimitiveTopology.TriangleList; ctx.VertexShader.Set(vs); ctx.PixelShader.Set(ps); ctx.VertexShader.SetConstantBuffer(0, constants); ctx.PixelShader.SetConstantBuffer(0, constants); ctx.PixelShader.SetSampler(0, sampler);
                        foreach (var draw in gpu.Draws)
                        {
                            var values = new[] { new Vector4(V(eye), (float)Math.Tan(fov * Math.PI / 360)), new Vector4(forward, width / (float)height), new Vector4(right, 0.001f), new Vector4(top, 10000), new Vector4(normals ? 1 : 0, specular ? 1 : 0, draw.Alpha ? 1 : 0, draw.Reflection), Vector4.One };
                            ctx.UpdateSubresource(values, constants); ctx.OutputMerger.SetDepthStencilState(draw.Alpha ? alphaDepth : depthState); ctx.InputAssembler.SetVertexBuffers(0, new VertexBufferBinding(draw.Vertices, 48, 0)); ctx.InputAssembler.SetIndexBuffer(draw.Indices, Format.R32_UInt, 0); ctx.PixelShader.SetShaderResources(0, draw.Diffuse, draw.Normal, draw.Specular); ctx.DrawIndexed(draw.Count, 0, 0);
                        }
                        ctx.OutputMerger.SetTargets((RenderTargetView)null);
                    }
                    desc.Format = Format.B8G8R8A8_UNorm; desc.BindFlags = BindFlags.None; desc.Usage = ResourceUsage.Staging; desc.CpuAccessFlags = CpuAccessFlags.Read;
                    using (var staging = new Texture2D(device, desc))
                    {
                        ctx.CopyResource(color, staging); var data = ctx.MapSubresource(staging, 0, MapMode.Read, SharpDX.Direct3D11.MapFlags.None); var bytes = new byte[width * height * 4];
                        try { for (int y = 0; y < height; y++) Marshal.Copy(IntPtr.Add(data.DataPointer, y * data.RowPitch), bytes, y * width * 4, width * 4); } finally { ctx.UnmapSubresource(staging, 0); }
                        bitmap = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, bytes, width * 4); bitmap.Freeze();
                    }
                }
                ctx.ClearState(); return true;
            }
            catch (Exception ex) { failed = true; Failure = ex.ToString(); Backend = "CPU fallback"; System.Diagnostics.Trace.TraceWarning(Failure); return false; }
        }
        const string Shader = @"
cbuffer C : register(b0) { float4 eyeFov, forwardAspect, rightNear, upFar, flags, baseColor; }
Texture2D diffuseMap:register(t0); Texture2D normalMap:register(t1); Texture2D specMap:register(t2); SamplerState sampler0:register(s0);
struct Input { float3 pos:POSITION; float3 normal:NORMAL; float4 tangent:TANGENT; float2 uv:TEXCOORD0; };
struct Pixel { float4 clip:SV_POSITION; float3 pos:TEXCOORD0; float3 normal:TEXCOORD1; float4 tangent:TEXCOORD2; float2 uv:TEXCOORD3; };
Pixel VS(Input i) { Pixel o; float3 p=i.pos-eyeFov.xyz; float z=dot(p,forwardAspect.xyz); o.clip=float4(dot(p,rightNear.xyz)/eyeFov.w,dot(p,upFar.xyz)*forwardAspect.w/eyeFov.w,z*upFar.w/(upFar.w-rightNear.w)-rightNear.w*upFar.w/(upFar.w-rightNear.w),z); o.pos=i.pos; o.normal=i.normal; o.tangent=i.tangent; o.uv=i.uv; return o; }
float4 PS(Pixel i):SV_TARGET { float4 d=diffuseMap.Sample(sampler0,i.uv); float3 n=normalize(i.normal); if(flags.x>0.5) { float2 xy=normalMap.Sample(sampler0,i.uv).rg*2-1; float nz=sqrt(abs(1-dot(xy,xy))); float3 t=normalize(i.tangent.xyz-n*dot(n,i.tangent.xyz)); float3 b=normalize(cross(n,t))*i.tangent.w; n=normalize(xy.x*t+xy.y*b+nz*n); } float3 key=normalize(float3(-2,-3,4)),fill=normalize(float3(2,3,1)); float light=0.25+0.7*saturate(dot(n,key))+0.25*saturate(dot(n,fill)); float spec=0; if(flags.y>0.5) { float2 s=specMap.Sample(sampler0,i.uv).rg; float3 h=normalize(key+normalize(eyeFov.xyz-i.pos)); spec=s.x*s.x*flags.w*pow(saturate(dot(n,h)),max(1,s.y*s.y*7)); } float a=flags.z>0.5?d.a:1; clip(a-0.01); return float4(pow(saturate(pow(d.rgb,2.2)*light+spec),1/2.2),a); }
";
    }
}
