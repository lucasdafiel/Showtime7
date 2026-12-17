using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Showtime7.Core
{
    /// <summary>
    /// Gera marcações oficiais da quadra 50m x 28m (linhas, círculo central, áreas Fut7 e faixas no gramado)
    /// em apenas 2 malhas combinadas (2 draw calls), sem colliders e 100% compatível com URP leve.
    /// </summary>
    public class ArenaFieldMarkings : MonoBehaviour
    {
        [Header("Dimensões da Arena (alinhadas ao Ground 50m x 28m)")]
        [SerializeField] private float fieldLength = 50f;
        [SerializeField] private float fieldWidth = 28f;
        [SerializeField] private float borderInset = 0.25f;

        [Header("Marcações de Futebol 7")]
        [SerializeField] private float lineWidth = 0.14f;
        [SerializeField] private float centerCircleRadius = 4.5f;
        [SerializeField] private float penaltyBoxDepth = 8.5f;
        [SerializeField] private float penaltyBoxWidth = 14.5f;
        [SerializeField] private float penaltySpotDistance = 7.5f;
        [SerializeField] private float linesHeightY = 0.018f;

        [Header("Faixas de Gramado (Referência de Velocidade)")]
        [SerializeField] private bool drawTurfStripes = true;
        [SerializeField] private int stripeCount = 10;
        [SerializeField] private float stripesHeightY = 0.010f;
        [SerializeField] private Color stripeTint = new Color(0.02f, 0.10f, 0.03f, 0.14f);

        [Header("Visual das Linhas")]
        [SerializeField] private Color lineColor = new Color(0.95f, 0.97f, 0.98f, 0.92f);

        private Material _lineMat;
        private Material _stripeMat;
        private Mesh _linesMesh;
        private Mesh _stripesMesh;

        private void Start()
        {
            RebuildMarkings();
        }

        private void OnDestroy()
        {
            if (_lineMat != null) Destroy(_lineMat);
            if (_stripeMat != null) Destroy(_stripeMat);
            if (_linesMesh != null) Destroy(_linesMesh);
            if (_stripesMesh != null) Destroy(_stripesMesh);
        }

        [ContextMenu("Reconstruir Marcações da Quadra")]
        public void RebuildMarkings()
        {
            ClearChildren();

            Shader unlitShader = Shader.Find("Sprites/Default");

            if (drawTurfStripes && stripeCount > 1)
            {
                _stripeMat = new Material(unlitShader) { color = stripeTint };
                _stripesMesh = BuildStripesMesh();
                CreateMeshChild("TurfStripes", _stripesMesh, _stripeMat);
            }

            _lineMat = new Material(unlitShader) { color = lineColor };
            _linesMesh = BuildLinesMesh();
            CreateMeshChild("FieldLines", _linesMesh, _lineMat);
        }

        private void ClearChildren()
        {
            for (int i = transform.childCount - 1; i >= 0; i--)
            {
                GameObject child = transform.GetChild(i).gameObject;
                if (Application.isPlaying) Destroy(child);
                else DestroyImmediate(child);
            }
        }

        private void CreateMeshChild(string objName, Mesh mesh, Material mat)
        {
            GameObject go = new GameObject(objName);
            go.transform.SetParent(transform, false);

            MeshFilter mf = go.AddComponent<MeshFilter>();
            mf.sharedMesh = mesh;

            MeshRenderer mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;
        }

        private Mesh BuildStripesMesh()
        {
            List<Vector3> verts = new List<Vector3>();
            List<int> tris = new List<int>();

            float halfL = fieldLength * 0.5f;
            float halfW = fieldWidth * 0.5f;
            float stripeWidth = fieldLength / stripeCount;

            for (int i = 0; i < stripeCount; i += 2)
            {
                float xMin = -halfL + i * stripeWidth;
                float xMax = xMin + stripeWidth;
                AddRect(verts, tris, xMin, xMax, -halfW, halfW, stripesHeightY);
            }

            return FinalizeMesh("TurfStripesMesh", verts, tris);
        }

        private Mesh BuildLinesMesh()
        {
            List<Vector3> verts = new List<Vector3>();
            List<int> tris = new List<int>();

            float halfL = fieldLength * 0.5f - borderInset;
            float halfW = fieldWidth * 0.5f - borderInset;
            float hw = lineWidth * 0.5f;
            float y = linesHeightY;

            // 1. Perímetro da quadra
            AddRect(verts, tris, -halfL - hw, halfL + hw, halfW - hw, halfW + hw, y);
            AddRect(verts, tris, -halfL - hw, halfL + hw, -halfW - hw, -halfW + hw, y);
            AddRect(verts, tris, -halfL - hw, -halfL + hw, -halfW - hw, halfW + hw, y);
            AddRect(verts, tris, halfL - hw, halfL + hw, -halfW - hw, halfW + hw, y);

            // 2. Linha de meio-campo
            AddRect(verts, tris, -hw, hw, -halfW, halfW, y);

            // 3. Círculo central e ponto de saída
            AddRing(verts, tris, Vector2.zero, centerCircleRadius - hw, centerCircleRadius + hw, 48, 0f, Mathf.PI * 2f, y);
            AddDisc(verts, tris, Vector2.zero, 0.28f, 20, y);

            // 4. Áreas de gol (esquerda e direita) + Marca da Cal
            float boxHalfW = penaltyBoxWidth * 0.5f;
            AddPenaltyBox(verts, tris, -halfL, 1f, penaltyBoxDepth, boxHalfW, hw, y);
            AddPenaltyBox(verts, tris, halfL, -1f, penaltyBoxDepth, boxHalfW, hw, y);

            AddDisc(verts, tris, new Vector2(-halfL + penaltySpotDistance, 0f), 0.22f, 16, y);
            AddDisc(verts, tris, new Vector2(halfL - penaltySpotDistance, 0f), 0.22f, 16, y);

            return FinalizeMesh("FieldLinesMesh", verts, tris);
        }

        private static void AddPenaltyBox(
            List<Vector3> verts, List<int> tris,
            float goalLineX, float inwardDir, float depth, float halfW, float hw, float y)
        {
            float frontX = goalLineX + inwardDir * depth;
            float xMin = Mathf.Min(goalLineX, frontX);
            float xMax = Mathf.Max(goalLineX, frontX);

            // Linha frontal da área
            AddRect(verts, tris, frontX - hw, frontX + hw, -halfW - hw, halfW + hw, y);
            // Linhas laterais superior e inferior da área
            AddRect(verts, tris, xMin, xMax, halfW - hw, halfW + hw, y);
            AddRect(verts, tris, xMin, xMax, -halfW - hw, -halfW + hw, y);

            // Meia-lua frontal
            float arcRadius = 2.6f;
            float startAngle = inwardDir > 0f ? -Mathf.PI * 0.5f : Mathf.PI * 0.5f;
            float endAngle = inwardDir > 0f ? Mathf.PI * 0.5f : Mathf.PI * 1.5f;
            AddRing(verts, tris, new Vector2(frontX, 0f), arcRadius - hw, arcRadius + hw, 24, startAngle, endAngle, y);
        }

        private static void AddRect(List<Vector3> verts, List<int> tris, float xMin, float xMax, float zMin, float zMax, float y)
        {
            int start = verts.Count;
            verts.Add(new Vector3(xMin, y, zMin));
            verts.Add(new Vector3(xMin, y, zMax));
            verts.Add(new Vector3(xMax, y, zMax));
            verts.Add(new Vector3(xMax, y, zMin));

            tris.Add(start + 0); tris.Add(start + 1); tris.Add(start + 2);
            tris.Add(start + 0); tris.Add(start + 2); tris.Add(start + 3);
        }

        private static void AddRing(
            List<Vector3> verts, List<int> tris, Vector2 center,
            float innerR, float outerR, int segments, float startRad, float endRad, float y)
        {
            float step = (endRad - startRad) / segments;
            for (int i = 0; i < segments; i++)
            {
                float a0 = startRad + i * step;
                float a1 = a0 + step;

                float c0 = Mathf.Cos(a0), s0 = Mathf.Sin(a0);
                float c1 = Mathf.Cos(a1), s1 = Mathf.Sin(a1);

                int start = verts.Count;
                verts.Add(new Vector3(center.x + c0 * innerR, y, center.y + s0 * innerR));
                verts.Add(new Vector3(center.x + c1 * innerR, y, center.y + s1 * innerR));
                verts.Add(new Vector3(center.x + c1 * outerR, y, center.y + s1 * outerR));
                verts.Add(new Vector3(center.x + c0 * outerR, y, center.y + s0 * outerR));

                tris.Add(start + 0); tris.Add(start + 1); tris.Add(start + 2);
                tris.Add(start + 0); tris.Add(start + 2); tris.Add(start + 3);
            }
        }

        private static void AddDisc(List<Vector3> verts, List<int> tris, Vector2 center, float radius, int segments, float y)
        {
            int centerIdx = verts.Count;
            verts.Add(new Vector3(center.x, y, center.y));

            float step = (Mathf.PI * 2f) / segments;
            for (int i = 0; i <= segments; i++)
            {
                float a = i * step;
                verts.Add(new Vector3(center.x + Mathf.Cos(a) * radius, y, center.y + Mathf.Sin(a) * radius));
            }

            for (int i = 0; i < segments; i++)
            {
                tris.Add(centerIdx);
                tris.Add(centerIdx + 1 + i + 1);
                tris.Add(centerIdx + 1 + i);
            }
        }

        private static Mesh FinalizeMesh(string meshName, List<Vector3> verts, List<int> tris)
        {
            Mesh mesh = new Mesh { name = meshName };
            mesh.SetVertices(verts);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}