using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace Karaoke
{
    /// <summary>
    /// 太い縁取り。文字の頂点を円周上の複数方向にずらしたコピーを後ろに重ねる。
    /// 標準の Outline（斜め4方向のみ）は太くすると形が崩れてぼやけるため、その代わりに使う。
    /// </summary>
    public class ThickOutline : BaseMeshEffect
    {
        public Color color = Color.black;
        [Min(0f)] public float width = 6f;
        [Range(4, 32), Tooltip("ずらす方向の数。多いほど縁が滑らか（頂点数は増える）")]
        public int directions = 16;

        [Tooltip("縁取りのさらに外側に付ける光（width の外側の太さ）。0 で無し")]
        [Min(0f)] public float glowWidth;
        public Color glowColor = new Color(1f, 1f, 1f, 0.5f);

        static readonly List<UIVertex> src = new List<UIVertex>();
        static readonly List<UIVertex> dst = new List<UIVertex>();

        public override void ModifyMesh(VertexHelper vh)
        {
            if (!IsActive() || vh.currentVertCount == 0) return;
            if (width <= 0f && glowWidth <= 0f) return;
            src.Clear();
            dst.Clear();
            vh.GetUIVertexStream(src);

            int n = Mathf.Max(4, directions);
            if (glowWidth > 0f && glowColor.a > 0f) AddRing(width + glowWidth, n, glowColor);
            if (width > 0f)
            {
                AddRing(width, n, color);
                // 細い隙間が出ないよう、半分の太さの輪も重ねる
                if (width > 3f) AddRing(width * 0.5f, Mathf.Max(4, n / 2), color);
            }
            dst.AddRange(src); // 本体は最後（いちばん手前）

            vh.Clear();
            vh.AddUIVertexTriangleStream(dst);
        }

        void AddRing(float r, int n, Color col)
        {
            for (int d = 0; d < n; d++)
            {
                float a = d * Mathf.PI * 2f / n;
                var offset = new Vector3(Mathf.Cos(a) * r, Mathf.Sin(a) * r, 0f);
                foreach (var v in src)
                {
                    var c = v;
                    c.position += offset;
                    Color32 vc = col;
                    vc.a = (byte)(vc.a * v.color.a / 255);
                    c.color = vc;
                    dst.Add(c);
                }
            }
        }
    }
}
