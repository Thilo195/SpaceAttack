using UnityEngine;
using UnityEngine.Rendering;

namespace VoxelStarship.EditorMode
{
    public class ShipyardBoundsVisualizer : MonoBehaviour
    {
        [SerializeField] private ShipGrid shipGrid;
        [SerializeField] private Color boundsColor = new Color(0.25f, 0.75f, 1f, 0.45f);
        [SerializeField] private Color floorGridColor = new Color(0.5f, 0.6f, 0.7f, 0.18f);
        [SerializeField] private float lineWidth = 0.035f;

        private Material _lineMat;
        private Transform _boundsRoot;

        private void Start()
        {
            if (shipGrid == null) shipGrid = FindAnyObjectByType<ShipGrid>();
            if (shipGrid == null) return;

            Shader shader = Shader.Find("Sprites/Default");
            _lineMat = new Material(shader);

            var rootGo = new GameObject("ShipyardBoundsVisuals");
            rootGo.transform.SetParent(transform, false);
            _boundsRoot = rootGo.transform;

            RefreshBounds();
        }

        public void RefreshBounds()
        {
            if (shipGrid == null || _lineMat == null || _boundsRoot == null) return;

            for (int i = _boundsRoot.childCount - 1; i >= 0; i--)
            {
                Destroy(_boundsRoot.GetChild(i).gameObject);
            }

            BuildBoundsWireframe();
            BuildOriginFloorGrid();
        }

        private void OnDestroy()
        {
            if (_lineMat != null) Destroy(_lineMat);
        }

        private void BuildBoundsWireframe()
        {
            BoundsInt b = shipGrid.ShipyardBounds;
            float s = shipGrid.GridScale;
            float borderWidth = b.size.x >= 80 ? lineWidth * 3.0f : lineWidth;

            // Cell centers sit at integer coordinates, so outer faces sit +/- 0.5 around min and max-1
            Vector3 min = new Vector3(b.xMin - 0.5f, b.yMin - 0.5f, b.zMin - 0.5f) * s;
            Vector3 max = new Vector3(b.xMax - 0.5f, b.yMax - 0.5f, b.zMax - 0.5f) * s;

            Vector3 c000 = new(min.x, min.y, min.z);
            Vector3 c100 = new(max.x, min.y, min.z);
            Vector3 c101 = new(max.x, min.y, max.z);
            Vector3 c001 = new(min.x, min.y, max.z);
            Vector3 c010 = new(min.x, max.y, min.z);
            Vector3 c110 = new(max.x, max.y, min.z);
            Vector3 c111 = new(max.x, max.y, max.z);
            Vector3 c011 = new(min.x, max.y, max.z);

            CreateLoop("Bounds_Bottom", new[] { c000, c100, c101, c001 }, boundsColor, borderWidth);
            CreateLoop("Bounds_Top", new[] { c010, c110, c111, c011 }, boundsColor, borderWidth);
            CreateSegment("Bounds_Pillar1", c000, c010, boundsColor, borderWidth);
            CreateSegment("Bounds_Pillar2", c100, c110, boundsColor, borderWidth);
            CreateSegment("Bounds_Pillar3", c101, c111, boundsColor, borderWidth);
            CreateSegment("Bounds_Pillar4", c001, c011, boundsColor, borderWidth);
        }

        private void BuildOriginFloorGrid()
        {
            BoundsInt b = shipGrid.ShipyardBounds;
            float s = shipGrid.GridScale;
            float y = -0.5f * s;

            float xMin = (b.xMin - 0.5f) * s;
            float xMax = (b.xMax - 0.5f) * s;
            float zMin = (b.zMin - 0.5f) * s;
            float zMax = (b.zMax - 0.5f) * s;

            // Use clean 5-cell major grid spacing for huge capital drydocks so performance & readability stay crisp
            int step = Mathf.Max(b.size.x, b.size.z) >= 80 ? 5 : 1;
            float gridW = step > 1 ? lineWidth * 1.4f : lineWidth * 0.5f;

            for (int x = b.xMin; x <= b.xMax; x += step)
            {
                float wx = (x - 0.5f) * s;
                Color col = (x == 0) ? new Color(0.25f, 0.85f, 1f, 0.35f) : floorGridColor;
                CreateSegment($"GridX_{x}", new Vector3(wx, y, zMin), new Vector3(wx, y, zMax), col, gridW);
            }

            for (int z = b.zMin; z <= b.zMax; z += step)
            {
                float wz = (z - 0.5f) * s;
                Color col = (z == 0) ? new Color(0.25f, 0.85f, 1f, 0.35f) : floorGridColor;
                CreateSegment($"GridZ_{z}", new Vector3(xMin, y, wz), new Vector3(xMax, y, wz), col, gridW);
            }
        }

        private void CreateLoop(string name, Vector3[] points, Color color, float width)
        {
            LineRenderer lr = CreateLineObject(name, color, width);
            lr.loop = true;
            lr.positionCount = points.Length;
            lr.SetPositions(points);
        }

        private void CreateSegment(string name, Vector3 a, Vector3 b, Color color, float width)
        {
            LineRenderer lr = CreateLineObject(name, color, width);
            lr.loop = false;
            lr.positionCount = 2;
            lr.SetPosition(0, a);
            lr.SetPosition(1, b);
        }

        private LineRenderer CreateLineObject(string objName, Color color, float width)
        {
            var go = new GameObject(objName);
            go.transform.SetParent(_boundsRoot != null ? _boundsRoot : transform, false);
            var lr = go.AddComponent<LineRenderer>();
            lr.sharedMaterial = _lineMat;
            lr.startColor = color;
            lr.endColor = color;
            lr.startWidth = width;
            lr.endWidth = width;
            lr.useWorldSpace = true;
            lr.shadowCastingMode = ShadowCastingMode.Off;
            lr.receiveShadows = false;
            return lr;
        }
    }
}