using System;
using System.Collections.Generic;
using UnityEngine;

// Builds low-poly meshes from boxes, wedges, cylinders, rings and lofted shells, with one
// submesh per material. Used by VehicleAssetBuilder to make the vehicles' models.
public class MeshKit
{
    readonly List<Vector3> vertices = new List<Vector3>();
    readonly List<Vector3> normals = new List<Vector3>();
    readonly List<Vector2> uvs = new List<Vector2>();
    readonly List<List<int>> triangles = new List<List<int>>();

    public MeshKit(int submeshCount)
    {
        for (int i = 0; i < submeshCount; i++) triangles.Add(new List<int>());
    }

    int Add(Vector3 position, Vector3 normal)
    {
        vertices.Add(position);
        normals.Add(normal);
        uvs.Add(new Vector2(position.x + position.z, position.y));
        return vertices.Count - 1;
    }

    // A flat polygon (3 or 4 points), turned so its front faces away from "inside".
    public void Face(int submesh, Vector3 inside, params Vector3[] points)
    {
        Vector3 normal = Vector3.zero;
        for (int i = 1; i < points.Length - 1; i++)
            normal += Vector3.Cross(points[i] - points[0], points[i + 1] - points[0]);
        if (normal.sqrMagnitude < 1e-12f) return;
        Vector3 center = Vector3.zero;
        foreach (Vector3 point in points) center += point;
        center /= points.Length;
        if (Vector3.Dot(normal, center - inside) < 0f)
        {
            Array.Reverse(points);
            normal = -normal;
        }
        normal.Normalize();

        int first = Add(points[0], normal);
        for (int i = 1; i < points.Length; i++) Add(points[i], normal);
        List<int> list = triangles[submesh];
        for (int i = 1; i < points.Length - 1; i++)
        {
            if (Vector3.Cross(points[i] - points[0], points[i + 1] - points[0]).sqrMagnitude < 1e-12f) continue;
            list.Add(first);
            list.Add(first + i);
            list.Add(first + i + 1);
        }
    }

    // A six-sided solid from 8 corners: bottom ring 0-3, top ring 4-7 in the same order.
    // Any convex shape works: boxes, wedges, tapered blocks.
    public void Hex(int submesh, params Vector3[] c)
    {
        Vector3 inside = Vector3.zero;
        foreach (Vector3 corner in c) inside += corner;
        inside /= 8f;
        Face(submesh, inside, c[0], c[1], c[2], c[3]);
        Face(submesh, inside, c[4], c[5], c[6], c[7]);
        Face(submesh, inside, c[0], c[1], c[5], c[4]);
        Face(submesh, inside, c[1], c[2], c[6], c[5]);
        Face(submesh, inside, c[2], c[3], c[7], c[6]);
        Face(submesh, inside, c[3], c[0], c[4], c[7]);
    }

    public void Box(int submesh, Vector3 min, Vector3 max)
    {
        Hex(submesh,
            new Vector3(min.x, min.y, min.z), new Vector3(max.x, min.y, min.z),
            new Vector3(max.x, min.y, max.z), new Vector3(min.x, min.y, max.z),
            new Vector3(min.x, max.y, min.z), new Vector3(max.x, max.y, min.z),
            new Vector3(max.x, max.y, max.z), new Vector3(min.x, max.y, max.z));
    }

    public void BoxCentered(int submesh, Vector3 center, Vector3 size)
    {
        Box(submesh, center - size * 0.5f, center + size * 0.5f);
    }

    // A box running from one point to another (e.g. a limb or a strut).
    public void Beam(int submesh, Vector3 from, Vector3 to, float width, float depth, Vector3 upHint)
    {
        Vector3 along = to - from;
        if (along.sqrMagnitude < 1e-8f) return;
        Vector3 forward = along.normalized;
        Vector3 side = Vector3.Cross(upHint, forward);
        if (side.sqrMagnitude < 1e-6f) side = Vector3.Cross(Vector3.forward, forward);
        side = side.normalized * (width * 0.5f);
        Vector3 up = Vector3.Cross(forward, side).normalized * (depth * 0.5f);
        Hex(submesh,
            from - side - up, from + side - up, to + side - up, to - side - up,
            from - side + up, from + side + up, to + side + up, to - side + up);
    }

    static void Basis(Vector3 axis, out Vector3 u, out Vector3 v)
    {
        axis.Normalize();
        u = Vector3.Cross(axis, Mathf.Abs(axis.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
        v = Vector3.Cross(axis, u).normalized;
    }

    // A cylinder from start to end. Smooth sides unless faceted.
    public void Cylinder(int submesh, Vector3 start, Vector3 end, float radius, int segments, bool caps = true, bool faceted = false, float endRadius = -1f)
    {
        if (endRadius < 0f) endRadius = radius;
        Vector3 axis = end - start;
        if (axis.sqrMagnitude < 1e-8f) return;
        Basis(axis, out Vector3 u, out Vector3 v);
        List<int> list = triangles[submesh];
        float slope = (radius - endRadius) / axis.magnitude;

        for (int i = 0; i < segments; i++)
        {
            float a0 = i * Mathf.PI * 2f / segments;
            float a1 = (i + 1) * Mathf.PI * 2f / segments;
            Vector3 d0 = u * Mathf.Cos(a0) + v * Mathf.Sin(a0);
            Vector3 d1 = u * Mathf.Cos(a1) + v * Mathf.Sin(a1);
            if (faceted)
            {
                Face(submesh, start + axis * 0.5f, start + d0 * radius, start + d1 * radius, end + d1 * endRadius, end + d0 * endRadius);
                continue;
            }
            Vector3 n0 = (d0 + axis.normalized * slope).normalized;
            Vector3 n1 = (d1 + axis.normalized * slope).normalized;
            int p0 = Add(start + d0 * radius, n0);
            int p1 = Add(start + d1 * radius, n1);
            int p2 = Add(end + d1 * endRadius, n1);
            int p3 = Add(end + d0 * endRadius, n0);
            // Wound so the outside faces out.
            if (Vector3.Dot(Vector3.Cross(vertices[p1] - vertices[p0], vertices[p2] - vertices[p0]), d0 + d1) < 0f)
            {
                list.Add(p0); list.Add(p2); list.Add(p1);
                list.Add(p0); list.Add(p3); list.Add(p2);
            }
            else
            {
                list.Add(p0); list.Add(p1); list.Add(p2);
                list.Add(p0); list.Add(p2); list.Add(p3);
            }
        }
        if (!caps) return;
        Disc(submesh, start, -axis, radius, segments);
        Disc(submesh, end, axis, endRadius, segments);
    }

    // A flat disc facing along normal.
    public void Disc(int submesh, Vector3 center, Vector3 normal, float radius, int segments)
    {
        Basis(normal, out Vector3 u, out Vector3 v);
        Vector3 inside = center - normal.normalized;
        for (int i = 0; i < segments; i++)
        {
            float a0 = i * Mathf.PI * 2f / segments;
            float a1 = (i + 1) * Mathf.PI * 2f / segments;
            Face(submesh, inside, center,
                center + (u * Mathf.Cos(a0) + v * Mathf.Sin(a0)) * radius,
                center + (u * Mathf.Cos(a1) + v * Mathf.Sin(a1)) * radius);
        }
    }

    // A ring (torus) around axis.
    public void Ring(int submesh, Vector3 center, Vector3 axis, float radius, float thickness, int segments, int sides)
    {
        Basis(axis, out Vector3 u, out Vector3 v);
        Vector3 n = axis.normalized;
        List<int> list = triangles[submesh];
        int start = vertices.Count;
        for (int i = 0; i <= segments; i++)
        {
            float a = i * Mathf.PI * 2f / segments;
            Vector3 radial = u * Mathf.Cos(a) + v * Mathf.Sin(a);
            Vector3 ringCenter = center + radial * radius;
            for (int j = 0; j <= sides; j++)
            {
                float b = j * Mathf.PI * 2f / sides;
                Vector3 normal = radial * Mathf.Cos(b) + n * Mathf.Sin(b);
                Add(ringCenter + normal * thickness, normal);
            }
        }
        for (int i = 0; i < segments; i++)
        {
            for (int j = 0; j < sides; j++)
            {
                int a = start + i * (sides + 1) + j;
                int b = a + sides + 1;
                AddQuadOutward(list, a, b, b + 1, a + 1);
            }
        }
    }

    void AddQuadOutward(List<int> list, int a, int b, int c, int d)
    {
        Vector3 faceNormal = Vector3.Cross(vertices[b] - vertices[a], vertices[c] - vertices[a]);
        Vector3 averageNormal = normals[a] + normals[b] + normals[c] + normals[d];
        if (Vector3.Dot(faceNormal, averageNormal) < 0f)
        {
            list.Add(a); list.Add(c); list.Add(b);
            list.Add(a); list.Add(d); list.Add(c);
        }
        else
        {
            list.Add(a); list.Add(b); list.Add(c);
            list.Add(a); list.Add(c); list.Add(d);
        }
    }

    // A tire: a cylinder along axis whose tread alternates between two radii, with flat sides.
    public void Tread(int submesh, Vector3 center, Vector3 axis, float radius, float grooveDepth, float width, int segments)
    {
        Basis(axis, out Vector3 u, out Vector3 v);
        Vector3 half = axis.normalized * (width * 0.5f);
        for (int i = 0; i < segments; i++)
        {
            float r = i % 2 == 0 ? radius : radius - grooveDepth;
            float rNext = (i + 1) % 2 == 0 ? radius : radius - grooveDepth;
            float a0 = i * Mathf.PI * 2f / segments;
            float a1 = (i + 1) * Mathf.PI * 2f / segments;
            Vector3 d0 = u * Mathf.Cos(a0) + v * Mathf.Sin(a0);
            Vector3 d1 = u * Mathf.Cos(a1) + v * Mathf.Sin(a1);
            Face(submesh, center, center + d0 * r - half, center + d1 * r - half, center + d1 * r + half, center + d0 * r + half);
            // The step up or down to the next block.
            if (!Mathf.Approximately(r, rNext))
            {
                // The step faces the lower block.
                Vector3 tangent = -u * Mathf.Sin(a1) + v * Mathf.Cos(a1);
                Vector3 stepCenter = center + d1 * (r + rNext) * 0.5f;
                Vector3 inside = stepCenter + tangent * (rNext > r ? 0.01f : -0.01f);
                Face(submesh, inside, center + d1 * r - half, center + d1 * rNext - half, center + d1 * rNext + half, center + d1 * r + half);
            }
            // Sidewalls.
            Face(submesh, center + half, center - half, center - half + d0 * r, center - half + d1 * r);
            Face(submesh, center - half, center + half, center + half + d1 * r, center + half + d0 * r);
        }
    }

    // A smooth shell lofted through elliptical sections (e.g. a fuselage). Each section is
    // center + (cos a * rx, sin a * ry) in the plane across "along"; the lower half can be
    // flattened and given its own submesh. Quads whose centre "skip" accepts are left out (to
    // cut an opening).
    public struct Section
    {
        public Vector3 center;
        public float rx;
        public float ry;

        public Section(float z, float y, float rx, float ry)
        {
            center = new Vector3(0f, y, z);
            this.rx = rx;
            this.ry = ry;
        }

        public Section(Vector3 center, float rx, float ry)
        {
            this.center = center;
            this.rx = rx;
            this.ry = ry;
        }
    }

    public void Loft(Section[] sections, int segments, int upperSubmesh, int lowerSubmesh, float bellyFlatten = 1f, Vector3? offset = null, Func<Vector3, bool> skip = null)
    {
        Vector3 shift = offset ?? Vector3.zero;
        int rings = sections.Length;
        Vector3[,] points = new Vector3[rings, segments + 1];
        for (int s = 0; s < rings; s++)
        {
            for (int i = 0; i <= segments; i++)
            {
                float a = i * Mathf.PI * 2f / segments;
                float sin = Mathf.Sin(a);
                float ry = sections[s].ry * (sin < 0f ? bellyFlatten : 1f);
                points[s, i] = sections[s].center + shift + new Vector3(Mathf.Cos(a) * sections[s].rx, sin * ry, 0f);
            }
        }

        int[,] index = new int[rings, segments + 1];
        for (int s = 0; s < rings; s++)
        {
            for (int i = 0; i <= segments; i++)
            {
                Vector3 around = points[s, (i + 1) % segments] - points[s, (i - 1 + segments) % segments];
                Vector3 along = points[Mathf.Min(s + 1, rings - 1), i] - points[Mathf.Max(s - 1, 0), i];
                Vector3 normal = Vector3.Cross(along, around);
                Vector3 outward = points[s, i] - (sections[s].center + shift);
                if (outward.sqrMagnitude < 1e-10f) outward = along * (s == 0 ? -1f : 1f);
                if (Vector3.Dot(normal, outward) < 0f) normal = -normal;
                if (normal.sqrMagnitude < 1e-12f) normal = outward;
                index[s, i] = Add(points[s, i], normal.normalized);
            }
        }

        for (int s = 0; s < rings - 1; s++)
        {
            for (int i = 0; i < segments; i++)
            {
                if (skip != null && skip((points[s, i] + points[s + 1, i] + points[s + 1, i + 1] + points[s, i + 1]) * 0.25f)) continue;
                float a = (i + 0.5f) * Mathf.PI * 2f / segments;
                List<int> list = triangles[Mathf.Sin(a) < -0.25f ? lowerSubmesh : upperSubmesh];
                AddQuadOutward(list, index[s, i], index[s + 1, i], index[s + 1, i + 1], index[s, i + 1]);
            }
        }
    }

    public Mesh Build(string name)
    {
        Mesh mesh = new Mesh { name = name };
        if (vertices.Count > 65000) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
        mesh.SetVertices(vertices);
        mesh.SetNormals(normals);
        mesh.SetUVs(0, uvs);
        mesh.subMeshCount = triangles.Count;
        for (int i = 0; i < triangles.Count; i++) mesh.SetTriangles(triangles[i], i);
        mesh.RecalculateBounds();
        mesh.RecalculateTangents();
        return mesh;
    }
}
