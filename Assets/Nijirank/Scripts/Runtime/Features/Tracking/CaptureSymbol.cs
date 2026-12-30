using UnityEngine;
using UnityEngine.UI;

namespace Nijirank.Features.Tracking
{
    // A 64-unit coordinate system for the mark and the six interactive region symbols.
    [RequireComponent(typeof(CanvasRenderer))]
    public sealed class CaptureSymbol : MaskableGraphic
    {
        public int Symbol;
        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            var rect = rectTransform.rect;
            var scale = rect.width / 64f;
            Vector2 P(float x, float y) => rect.center + new Vector2(x - 32, 32 - y) * scale;
            void Quad(Vector2 a, Vector2 b, Vector2 c, Vector2 d, Color tint)
            {
                int i = mesh.currentVertCount;
                mesh.AddVert(a, tint, default);
                mesh.AddVert(b, tint, default);
                mesh.AddVert(c, tint, default);
                mesh.AddVert(d, tint, default);
                mesh.AddTriangle(i,i+1,i+2);
                mesh.AddTriangle(i,i+2,i+3);
            }
            void Line(Vector2 a, Vector2 b, float width)
            {
                var axis = (b-a).normalized;
                var normal = new Vector2(-axis.y,axis.x) * (scale * width / 2);
                var end = axis * scale * .45f;
                Quad(a-normal-end,a+normal-end,b+normal+end,b-normal+end,color);
                var clear = new Color(color.r,color.g,color.b,0);
                for (int side = -1; side <= 1; side += 2)
                {
                    int j=mesh.currentVertCount;
                    var n=side*normal;
                    var edge=n.normalized * scale;
                    mesh.AddVert(a+n,color,default);
                    mesh.AddVert(a+n+edge,clear,default);
                    mesh.AddVert(b+n+edge,clear,default);
                    mesh.AddVert(b+n,color,default);
                    mesh.AddTriangle(j,j+1,j+2);
                    mesh.AddTriangle(j,j+2,j+3);
                }
            }
            void Curve(float x, float y, float cx, float cy, float x1, float y1, float width = 3)
            {
                var start=P(x,y);
                var last=start;
                for (int i=1;i<=16;i++)
                {
                    float t=i/16f, u=1-t;
                    var next=u*u*start+2*u*t*P(cx,cy)+t*t*P(x1,y1);
                    Line(last,next,width);
                    last=next;
                }
            }
            void Ring(float x,float y,float radius,float width)
            {
                var last=P(x+radius,y);
                for (int i=1;i<=32;i++)
                {
                    float a=i*Mathf.PI/16;
                    var next=P(x+radius*Mathf.Cos(a),y+radius*Mathf.Sin(a));
                    Line(last,next,width);
                    last=next;
                }
            }
            switch (Symbol)
            {
                case -1:
                    Quad(P(6,17),P(20,9),P(20,47),P(6,55),new Color32(32,163,179,255));
                    Quad(P(44,17),P(58,9),P(58,47),P(44,55),Color.white);
                    Quad(P(6,17),P(20,9),P(58,47),P(44,55),new Color32(79,205,222,255));
                    break;
                case 6:
                    Ring(24,21,10,4);
                    Curve(5,54,5,38,24,38,4);
                    Curve(24,38,43,38,43,54,4);
                    Curve(41,12,59,23,41,32,4);
                    Curve(47,38,59,41,59,54,4);
                    break;
                case 7:
                    Line(P(5,26),P(5,38),5); Line(P(16,16),P(16,48),5);
                    Line(P(27,5),P(27,59),5); Line(P(38,21),P(38,43),5);
                    Line(P(49,12),P(49,52),5); Line(P(60,26),P(60,38),5);
                    break;
                case 0:
                    Curve(3,32,32,-6,61,32); Curve(3,32,32,70,61,32);
                    Ring(32,32,10,3); Ring(32,32,2,3);
                    break;
                case 1:
                    Curve(4,27,13,14,29,26,4); Curve(35,26,51,14,60,27,4);
                    Curve(7,38,16,46,27,38); Curve(37,38,48,46,57,38);
                    break;
                case 2:
                    Curve(21,10,21,26,14,37);
                    Curve(43,10,43,26,50,37);
                    Curve(14,37,7,51,24,46); Curve(50,37,57,51,40,46);
                    Curve(24,46,32,55,40,46);
                    Line(P(3,30),P(7,25),3); Line(P(57,25),P(61,30),3);
                    break;
                case 3:
                    Curve(9,8,9,34,14,40); Curve(14,40,28,55,32,55);
                    Curve(55,8,55,34,50,40); Curve(50,40,36,55,32,55);
                    Line(P(32,14),P(32,37),3); Line(P(23,29),P(32,38),3); Line(P(32,38),P(41,29),3);
                    break;
                case 4:
                    Curve(4,31,24,12,32,20); Curve(32,20,40,12,60,31);
                    Curve(4,31,32,70,60,31); Curve(4,31,32,38,60,31);
                    break;
                case 5:
                    Curve(7,16,32,26,57,16); Curve(7,16,7,34,18,37);
                    Curve(57,16,57,34,46,37); 
                    Curve(18,20,15,53,32,53); Curve(46,20,49,53,32,53);
                    Line(P(32,21),P(32,32),3);
                    break;
            }
        }
    }
}
