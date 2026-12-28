using UnityEngine;
using UnityEngine.Rendering;

namespace VoxelStarship.Combat
{
    public class TacticalGridPlane : MonoBehaviour
    {
        [SerializeField] private float halfExtent = 200f;
        [SerializeField] private float cellSpacing = 20f;
        [SerializeField] private Color minorLineColor = new Color(0.25f, 0.55f, 0.85f, 0.14f);
        [SerializeField] private Color majorAxisColor = new Color(0.35f, 0.80f, 1f, 0.30f);
        [SerializeField] private float lineWidth = 0.12f;

        private Material _lineMat;

        private void Start()
        {
            _lineMat = new Material(Shader.Find("Sprites/Default"));
            BuildGrid();
        }

        private void OnDestroy()
        {
            if (_lineMat != null) Destroy(_lineMat);
        }

        private void BuildGrid()
        {
            int steps = Mathf.RoundToInt(halfExtent / Mathf.Max(2f, cellSpacing));
            for (int i = -steps; i <= steps; i++)
            {
                float pos = i * cellSpacing;
                bool isMajor = i == 0 || (i % 5 == 0);
                Color col = isMajor ? majorAxisColor : minorLineColor;
                float w = isMajor ? lineWidth * 1.4f : lineWidth;

                CreateLine($"GridX_{i}", new Vector3(pos, 0f, -halfExtent), new Vector3(pos, 0f, halfExtent), col, w);
                CreateLine($"GridZ_{i}", new Vector3(-halfExtent, 0f, pos), new Vector3(halfExtent, 0f, pos), col, w);
            }
        }

        private void CreateLine(string objName, Vector3 a, Vector3 b, Color color, float width)
        {
            var go = new GameObject(objName);
            go.transform.SetParent(transform, false);
            var lr = go.AddComponent<LineRenderer>();
            lr.sharedMaterial = _lineMat;
            lr.positionCount = 2;
            lr.SetPosition(0, a);
            lr.SetPosition(1, b);
            lr.startColor = color;
            lr.endColor = color;
            lr.startWidth = width;
            lr.endWidth = width;
            lr.useWorldSpace = true;
            lr.shadowCastingMode = ShadowCastingMode.Off;
            lr.receiveShadows = false;
        }
    }
}