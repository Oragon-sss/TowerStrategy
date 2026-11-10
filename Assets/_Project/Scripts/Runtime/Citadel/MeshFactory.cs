using System.Collections.Generic;
using UnityEngine;

namespace TowerStrategy.Citadel
{
    // Procedural meshes for the primitive-built citadel: bevelled boxes (also spheres), cylinders/cones and tori.
    // Meshes are cached by their parameters and shared between all parts.
    public static class MeshFactory
    {
        static readonly Dictionary<string, Mesh> Cache = new();

        public static Mesh Sphere(float diameter) => RoundedBox(Vector3.one * diameter, diameter * 0.5f, 6);

        // Box centred on the origin with rounded edges. radius == half the smallest side gives a capsule/sphere.
        public static Mesh RoundedBox(Vector3 size, float radius, int segments = 3)
        {
            string key = $"box{size.x:0.###}_{size.y:0.###}_{size.z:0.###}_{radius:0.###}_{segments}";
            if (Cache.TryGetValue(key, out var cached) && cached != null)
                return cached;

            Vector3 half = size * 0.5f;
            radius = Mathf.Min(radius, half.x, half.y, half.z);
            Vector3 inner = half - Vector3.one * radius;
            float[][] axis = { Coords(half.x, radius, segments), Coords(half.y, radius, segments), Coords(half.z, radius, segments) };

            var vertices = new List<Vector3>();
            var normals = new List<Vector3>();
            var triangles = new List<int>();
            for (int a = 0; a < 3; a++)
            for (int sign = -1; sign <= 1; sign += 2)
            {
                int u = (a + 1) % 3, v = (a + 2) % 3;
                var faceNormal = Vector3.zero;
                faceNormal[a] = sign;
                int nu = axis[u].Length, nv = axis[v].Length, start = vertices.Count;
                for (int i = 0; i < nu; i++)
                for (int j = 0; j < nv; j++)
                {
                    var p = Vector3.zero;
                    p[a] = sign * half[a];
                    p[u] = axis[u][i];
                    p[v] = axis[v][j];
                    var core = new Vector3(Mathf.Clamp(p.x, -inner.x, inner.x), Mathf.Clamp(p.y, -inner.y, inner.y), Mathf.Clamp(p.z, -inner.z, inner.z));
                    Vector3 n = (p - core).normalized;
                    vertices.Add(core + n * radius);
                    normals.Add(n);
                }
                for (int i = 0; i < nu - 1; i++)
                for (int j = 0; j < nv - 1; j++)
                {
                    int i00 = start + i * nv + j, i10 = i00 + nv, i01 = i00 + 1, i11 = i10 + 1;
                    AddQuad(vertices, triangles, faceNormal, i00, i10, i11, i01);
                }
            }
            return Store(key, vertices, normals, triangles);
        }

        // Frustum along Y centred on the origin (bottomRadius == topRadius gives a cylinder, topRadius 0 a cone).
        public static Mesh Frustum(float bottomRadius, float topRadius, float height, int sides = 24)
        {
            string key = $"fr{bottomRadius:0.###}_{topRadius:0.###}_{height:0.###}_{sides}";
            if (Cache.TryGetValue(key, out var cached) && cached != null)
                return cached;

            var vertices = new List<Vector3>();
            var normals = new List<Vector3>();
            var triangles = new List<int>();
            float y0 = -height * 0.5f, y1 = height * 0.5f;
            float slope = (bottomRadius - topRadius) / height;
            for (int i = 0; i <= sides; i++)
            {
                float t = i / (float)sides * Mathf.PI * 2f;
                var dir = new Vector3(Mathf.Cos(t), 0f, Mathf.Sin(t));
                var n = new Vector3(dir.x, slope, dir.z).normalized;
                vertices.Add(dir * bottomRadius + Vector3.up * y0);
                vertices.Add(dir * topRadius + Vector3.up * y1);
                normals.Add(n);
                normals.Add(n);
            }
            for (int i = 0; i < sides; i++)
            {
                int b0 = i * 2, t0 = b0 + 1, b1 = b0 + 2, t1 = b0 + 3;
                var outward = new Vector3(Mathf.Cos((i + 0.5f) / sides * Mathf.PI * 2f), 0f, Mathf.Sin((i + 0.5f) / sides * Mathf.PI * 2f));
                AddQuad(vertices, triangles, outward, b0, b1, t1, t0);
            }
            AddCap(vertices, normals, triangles, bottomRadius, y0, Vector3.down, sides);
            AddCap(vertices, normals, triangles, topRadius, y1, Vector3.up, sides);
            return Store(key, vertices, normals, triangles);
        }

        // Torus lying in the XZ plane.
        public static Mesh Torus(float majorRadius, float minorRadius, int majorSegments = 32, int minorSegments = 12)
        {
            string key = $"to{majorRadius:0.###}_{minorRadius:0.###}_{majorSegments}_{minorSegments}";
            if (Cache.TryGetValue(key, out var cached) && cached != null)
                return cached;

            var vertices = new List<Vector3>();
            var normals = new List<Vector3>();
            var triangles = new List<int>();
            for (int i = 0; i <= majorSegments; i++)
            {
                float a = i / (float)majorSegments * Mathf.PI * 2f;
                var dir = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                for (int j = 0; j <= minorSegments; j++)
                {
                    float b = j / (float)minorSegments * Mathf.PI * 2f;
                    Vector3 n = dir * Mathf.Cos(b) + Vector3.up * Mathf.Sin(b);
                    vertices.Add(dir * majorRadius + n * minorRadius);
                    normals.Add(n);
                }
            }
            int stride = minorSegments + 1;
            for (int i = 0; i < majorSegments; i++)
            for (int j = 0; j < minorSegments; j++)
            {
                int i00 = i * stride + j, i10 = i00 + stride, i01 = i00 + 1, i11 = i10 + 1;
                Vector3 n = (normals[i00] + normals[i11]).normalized;
                AddQuad(vertices, triangles, n, i00, i10, i11, i01);
            }
            return Store(key, vertices, normals, triangles);
        }

        // Axis coordinates that place vertices at even angles around the rounded edges.
        static float[] Coords(float half, float radius, int segments)
        {
            var list = new List<float>();
            float flat = half - radius;
            for (int i = segments; i >= 0; i--)
                list.Add(-flat - radius * Mathf.Tan(i / (float)segments * Mathf.PI * 0.25f));
            for (int i = 0; i <= segments; i++)
                list.Add(flat + radius * Mathf.Tan(i / (float)segments * Mathf.PI * 0.25f));
            return list.ToArray();
        }

        static void AddCap(List<Vector3> vertices, List<Vector3> normals, List<int> triangles, float radius, float y, Vector3 normal, int sides)
        {
            if (radius <= 0f)
                return;
            int centre = vertices.Count;
            vertices.Add(Vector3.up * y);
            normals.Add(normal);
            for (int i = 0; i <= sides; i++)
            {
                float t = i / (float)sides * Mathf.PI * 2f;
                vertices.Add(new Vector3(Mathf.Cos(t) * radius, y, Mathf.Sin(t) * radius));
                normals.Add(normal);
            }
            for (int i = 0; i < sides; i++)
                AddTriangle(vertices, triangles, normal, centre, centre + 1 + i, centre + 2 + i);
        }

        // Adds a quad split in two, each triangle wound so it faces along `outward`.
        static void AddQuad(List<Vector3> v, List<int> tris, Vector3 outward, int a, int b, int c, int d)
        {
            AddTriangle(v, tris, outward, a, b, c);
            AddTriangle(v, tris, outward, a, c, d);
        }

        static void AddTriangle(List<Vector3> v, List<int> tris, Vector3 outward, int a, int b, int c)
        {
            Vector3 n = Vector3.Cross(v[b] - v[a], v[c] - v[a]);
            if (n.sqrMagnitude < 1e-12f)
                return;
            if (Vector3.Dot(n, outward) < 0f)
                (b, c) = (c, b);
            tris.Add(a);
            tris.Add(b);
            tris.Add(c);
        }

        static Mesh Store(string key, List<Vector3> vertices, List<Vector3> normals, List<int> triangles)
        {
            var mesh = new Mesh { name = key, hideFlags = HideFlags.DontSave };
            mesh.SetVertices(vertices);
            mesh.SetNormals(normals);
            var white = new Color[vertices.Count];
            for (int i = 0; i < white.Length; i++)
                white[i] = Color.white;
            mesh.colors = white;
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateBounds();
            Cache[key] = mesh;
            return mesh;
        }
    }
}
