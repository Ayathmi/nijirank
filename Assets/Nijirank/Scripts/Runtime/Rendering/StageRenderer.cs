using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using Newtonsoft.Json.Linq;
using Object = UnityEngine.Object;

namespace Nijirank.Rendering
{
    internal sealed class PartDraw
    {
        public readonly RigPart Part;
        public readonly Mesh Mesh;
        public readonly MaterialPropertyBlock Properties = new();
        public readonly List<PartDraw> Masks = new(), Holes = new();
        public readonly int Blend;
        public readonly int Index;
        public bool Enabled => Part == null || (Part.Visible && Part.Tint.a > .001f);
        static readonly int Tint = Shader.PropertyToID("_Tint");
        public static readonly Comparison<PartDraw> Order = (a,b) =>
        {
            int z = b.Part.Z.CompareTo(a.Part.Z);
            return z == 0 ? a.Index.CompareTo(b.Index) : z;
        };

        public PartDraw(RigPart part, Texture2D texture, int index)
        {
            Part = part;
            Index = index;
            Mesh = new Mesh { name = part == null ? "Image" : (string)part.Source["name"] };
            Properties.SetTexture("_MainTex", texture);
            Properties.SetFloat("_Premul", part == null ? 0 : 1);
            Properties.SetColor(Tint, Color.white);
            if (part == null) return;
            Blend = (string)part.Source["blend_mode"] switch
            {
                "Multiply" => 1, "LinearDodge" or "Add" => 2, "Screen" => 3, _ => 0
            };
            Properties.SetFloat("_Threshold", (float?)part.Source["mask_threshold"] ?? .5f);
            Mesh.MarkDynamic();
            if (part.Vertices.Length >= 65535) Mesh.indexFormat = IndexFormat.UInt32;
            Mesh.vertices = part.Vertices;
            var uv = new Vector2[part.UV.Length];
            for (int i=0; i<uv.Length; i++) uv[i] = new Vector2(part.UV[i].x, 1-part.UV[i].y);
            Mesh.uv = uv;
            Mesh.triangles = part.Triangles;
        }

        public void ResolveMasks(Dictionary<uint,PartDraw> parts)
        {
            if (Part.Source["masks"] is not JArray masks) return;
            foreach (var m in masks)
                if (parts.TryGetValue((uint)m["source"],out var source))
                    ((string)m["mode"] == "DodgeMask" ? Holes : Masks).Add(source);
        }

        public static PartDraw Image(Texture2D texture)
        {
            var draw = new PartDraw(null, texture, 0);
            int w=texture.width, h=texture.height;
            draw.Mesh.vertices = new Vector3[] { new(0,0), new(w,0), new(w,h), new(0,h) };
            draw.Mesh.uv = new Vector2[] { new(0,1), new(1,1), new(1,0), new(0,0) };
            draw.Mesh.triangles = new[] {0,1,2,2,3,0};
            return draw;
        }

        public void UpdateVertices()
        {
            Mesh.SetVertices(Part.Vertices,0,Part.Vertices.Length,MeshUpdateFlags.DontRecalculateBounds);
            Properties.SetColor(Tint, Part.Tint);
        }
    }

    // One render target for the entire stage. The UI can be hidden without changing the render path.
    public sealed class StageRenderer : IDisposable
    {
        readonly CommandBuffer _commands = new() { name = "Nijirank stage" };
        readonly Material[] _layers = new Material[10];
        readonly int _pose = Shader.PropertyToID("_NijiPose");
        readonly int _light = Shader.PropertyToID("_NijiLight");
        readonly Material _composite = new(Resources.Load<Shader>("NijirankComposite"));
        readonly int _solo = Shader.PropertyToID("_NijiSingleActor");
        public RenderTexture Output { get; private set; }

        public StageRenderer()
        {
            var shader = Resources.Load<Shader>("NijirankStage");
            for (int i=0; i<_layers.Length; i++)
            {
                var material = _layers[i] = new Material(shader);
                bool mask = i >= 8;
                material.SetInt("_Src", (int)(i%4==1 ? BlendMode.DstColor : BlendMode.One));
                material.SetInt("_Dst", (int)((i%4) switch { 2 => BlendMode.One, 3 => BlendMode.OneMinusSrcColor, _ => BlendMode.OneMinusSrcAlpha }));
                material.SetInt("_Test", (int)(i>=4 && !mask ? CompareFunction.Equal : CompareFunction.Always));
                material.SetInt("_Ref", i==9 ? 0 : 1);
                material.SetInt("_Op", (int)(mask ? StencilOp.Replace : StencilOp.Keep));
                material.SetInt("_Channels", mask ? 0 : 15);
                material.SetFloat("_Masking", mask ? 1 : 0);
            }
        }

        public void Begin(int width, int height, Color background, Texture backdrop = null)
        {
            if (Output == null || Output.width != width || Output.height != height)
            {
                ReleaseTarget();
                Output = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32)
                    { name = "Nijirank stage", wrapMode = TextureWrapMode.Clamp };
                Output.Create();
            }
            _commands.Clear();
            _commands.SetRenderTarget(Output);
            var c = QualitySettings.activeColorSpace == ColorSpace.Linear ? background.linear : background;
            _commands.ClearRenderTarget(true, true, new Color(c.r*c.a, c.g*c.a, c.b*c.a, c.a));
            if (backdrop && c.a > 0 && backdrop.width > 0 && backdrop.height > 0)
            {
                float ratio = (float)width * backdrop.height / (height * backdrop.width);
                _commands.SetGlobalVector("_NijiBackdrop", c);
                _commands.SetGlobalVector("_NijiCover", new Vector4(Mathf.Min(1, ratio), Mathf.Min(1, 1 / ratio), 0, 0));
                _commands.Blit(backdrop, Output, _composite, 0);
            }
        }

        public void Draw(PuppetModel puppet, Vector2 center, Vector2 scale, float brightness = 1, float opacity = 1)
        {
            if (opacity <= 0) return;
            if (opacity < 1)
            {
                // Fade the assembled character once so overlapping parts don't show through.
                _commands.GetTemporaryRT(_solo, Output.width, Output.height, 24, FilterMode.Bilinear, RenderTextureFormat.ARGB32);
                _commands.SetRenderTarget(_solo);
                _commands.ClearRenderTarget(true, true, Color.clear);
            }
            _commands.SetGlobalFloat(_light, brightness);
            // Transform from model space (y down) into clip space.
            var offset = center - Vector2.Scale(puppet.Bounds.center, scale);
            _commands.SetGlobalVector(_pose, new Vector4(2*scale.x/Output.width, -2*scale.y/Output.height,
                2*offset.x/Output.width - 1, 1 - 2*offset.y/Output.height));
            foreach (var part in puppet.Draws)
            {
                if (!part.Enabled) continue;
                bool masked = part.Masks.Count + part.Holes.Count > 0;
                if (masked)
                {
                    _commands.ClearRenderTarget(RTClearFlags.Stencil,Color.clear,1,part.Masks.Count==0?1u:0u);
                    foreach (var p in part.Masks) if (p.Enabled) Submit(p,8);
                    foreach (var p in part.Holes) if (p.Enabled) Submit(p,9);
                }
                Submit(part,part.Blend+(masked?4:0));
            }
            if (opacity < 1)
            {
                _commands.SetGlobalFloat("_NijiOpacity", opacity);
                _commands.Blit(_solo, Output, _composite, 1);
                _commands.SetRenderTarget(Output);
                _commands.ReleaseTemporaryRT(_solo);
            }
        }

        void Submit(PartDraw part,int index) =>
            _commands.DrawMesh(part.Mesh, Matrix4x4.identity, _layers[index], 0, 0, part.Properties);

        public void End() => Graphics.ExecuteCommandBuffer(_commands);

        void ReleaseTarget()
        {
            if (!Output) return;
            Output.Release();
            Object.Destroy(Output);
            Output = null;
        }

        public void Dispose()
        {
            _commands.Release();
            Object.Destroy(_composite);
            ReleaseTarget();
            foreach (var m in _layers) Object.Destroy(m);
        }
    }
}
