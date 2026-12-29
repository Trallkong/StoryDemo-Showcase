using System.Collections.Generic;
using Godot;

public static class OceanClipmapMesh
{
	public static ArrayMesh BuildClipmap(int halfCells = 48, float baseCellSize = 0.35f, int ringCount = 8)
	{
		if (halfCells < 8)
		{
			halfCells = 8;
		}

		if (halfCells % 2 != 0)
		{
			halfCells += 1;
		}

		if (ringCount < 1)
		{
			ringCount = 1;
		}

		var vertices = new List<Vector3>(64000);
		var normals = new List<Vector3>(64000);
		var uvs = new List<Vector2>(64000);
		var colors = new List<Color>(64000);
		var indices = new List<int>(360000);
		var vertexMap = new Dictionary<(long, long), int>(64000);

		int GetVertex(long gx, long gz, float cellSize, float ringNorm)
		{
			var key = (gx, gz);
			if (vertexMap.TryGetValue(key, out int idx))
			{
				Color existing = colors[idx];
				if (cellSize > existing.R)
				{
					colors[idx] = new Color(cellSize, Mathf.Max(existing.G, ringNorm), 0.0f, 1.0f);
				}
				return idx;
			}

			float x = gx * baseCellSize;
			float z = gz * baseCellSize;
			idx = vertices.Count;
			vertices.Add(new Vector3(x, 0.0f, z));
			normals.Add(Vector3.Up);
			uvs.Add(new Vector2(x, z));
			colors.Add(new Color(cellSize, ringNorm, 0.0f, 1.0f));
			vertexMap[key] = idx;
			return idx;
		}

		void AddTriUp(int a, int b, int c)
		{
			// Godot uses clockwise front-face winding. For an upward-facing triangle (normal +Y),
			// (c - a).Cross(b - a) has positive Y.
			Vector3 va = vertices[a];
			Vector3 vb = vertices[b];
			Vector3 vc = vertices[c];
			float crossY = (vc - va).Cross(vb - va).Y;
			if (crossY < 0.0f)
			{
				indices.Add(a);
				indices.Add(c);
				indices.Add(b);
			}
			else
			{
				indices.Add(a);
				indices.Add(b);
				indices.Add(c);
			}
		}

		void AddQuad(int v00, int v10, int v11, int v01)
		{
			AddTriUp(v00, v10, v11);
			AddTriUp(v00, v11, v01);
		}

		int h = halfCells;
		int innerCut = h / 2;
		float ringDenom = Mathf.Max(1, ringCount - 1);

		for (int k = 0; k < ringCount; k++)
		{
			long scale = 1L << k;
			float cellSize = baseCellSize * scale;
			float ringNorm = k / ringDenom;
			bool hasStitch = k < ringCount - 1;
			int regMin = hasStitch ? -(h - 1) : -h;
			int regMax = hasStitch ? (h - 1) : h;

			int V(int ix, int iz) => GetVertex(ix * scale, iz * scale, cellSize, ringNorm);

			// Regular quads inside ring (skip inner cutout for rings k > 0).
			for (int iz = regMin; iz < regMax; iz++)
			{
				for (int ix = regMin; ix < regMax; ix++)
				{
					if (k > 0 && ix >= -innerCut && ix < innerCut && iz >= -innerCut && iz < innerCut)
					{
						continue;
					}

					int v00 = V(ix, iz);
					int v10 = V(ix + 1, iz);
					int v11 = V(ix + 1, iz + 1);
					int v01 = V(ix, iz + 1);
					AddQuad(v00, v10, v11, v01);
				}
			}

			if (!hasStitch)
			{
				continue;
			}

			// Zero-crack 1-cell border connecting inner ring (±(h-1), step 1) to outer boundary (±h, step 2).
			// North edge (iz = -h outer, -(h-1) inner)
			for (int ix = -(h - 2); ix <= h - 4; ix += 2)
			{
				int o0 = V(ix, -h);
				int o1 = V(ix + 2, -h);
				int i0 = V(ix, -(h - 1));
				int i1 = V(ix + 1, -(h - 1));
				int i2 = V(ix + 2, -(h - 1));
				AddTriUp(o0, o1, i1);
				AddTriUp(o0, i1, i0);
				AddTriUp(i1, o1, i2);
			}

			// South edge (iz = h outer, h-1 inner)
			for (int ix = -(h - 2); ix <= h - 4; ix += 2)
			{
				int o0 = V(ix, h);
				int o1 = V(ix + 2, h);
				int i0 = V(ix, h - 1);
				int i1 = V(ix + 1, h - 1);
				int i2 = V(ix + 2, h - 1);
				AddTriUp(o0, i1, o1);
				AddTriUp(o0, i0, i1);
				AddTriUp(i1, i2, o1);
			}

			// West edge (ix = -h outer, -(h-1) inner)
			for (int iz = -(h - 2); iz <= h - 4; iz += 2)
			{
				int o0 = V(-h, iz);
				int o1 = V(-h, iz + 2);
				int i0 = V(-(h - 1), iz);
				int i1 = V(-(h - 1), iz + 1);
				int i2 = V(-(h - 1), iz + 2);
				AddTriUp(o0, i1, o1);
				AddTriUp(o0, i0, i1);
				AddTriUp(i1, i2, o1);
			}

			// East edge (ix = h outer, h-1 inner)
			for (int iz = -(h - 2); iz <= h - 4; iz += 2)
			{
				int o0 = V(h, iz);
				int o1 = V(h, iz + 2);
				int i0 = V(h - 1, iz);
				int i1 = V(h - 1, iz + 1);
				int i2 = V(h - 1, iz + 2);
				AddTriUp(o0, o1, i1);
				AddTriUp(o0, i1, i0);
				AddTriUp(i1, o1, i2);
			}

			// 4 Symmetric Corner Fans (NW, NE, SW, SE)
			// NW
			{
				int oC = V(-h, -h);
				int oX = V(-(h - 2), -h);
				int oZ = V(-h, -(h - 2));
				int iC = V(-(h - 1), -(h - 1));
				int iX = V(-(h - 2), -(h - 1));
				int iZ = V(-(h - 1), -(h - 2));
				AddTriUp(oC, oX, iC);
				AddTriUp(oX, iX, iC);
				AddTriUp(oZ, oC, iC);
				AddTriUp(iZ, oZ, iC);
			}

			// NE
			{
				int oC = V(h, -h);
				int oX = V(h - 2, -h);
				int oZ = V(h, -(h - 2));
				int iC = V(h - 1, -(h - 1));
				int iX = V(h - 2, -(h - 1));
				int iZ = V(h - 1, -(h - 2));
				AddTriUp(oX, oC, iC);
				AddTriUp(iX, oX, iC);
				AddTriUp(oC, oZ, iC);
				AddTriUp(oZ, iZ, iC);
			}

			// SW
			{
				int oC = V(-h, h);
				int oX = V(-(h - 2), h);
				int oZ = V(-h, h - 2);
				int iC = V(-(h - 1), h - 1);
				int iX = V(-(h - 2), h - 1);
				int iZ = V(-(h - 1), h - 2);
				AddTriUp(oX, oC, iC);
				AddTriUp(iX, oX, iC);
				AddTriUp(oC, oZ, iC);
				AddTriUp(oZ, iZ, iC);
			}

			// SE
			{
				int oC = V(h, h);
				int oX = V(h - 2, h);
				int oZ = V(h, h - 2);
				int iC = V(h - 1, h - 1);
				int iX = V(h - 2, h - 1);
				int iZ = V(h - 1, h - 2);
				AddTriUp(oC, oX, iC);
				AddTriUp(oX, iX, iC);
				AddTriUp(oZ, oC, iC);
				AddTriUp(iZ, oZ, iC);
			}
		}

		var arrays = new Godot.Collections.Array();
		arrays.Resize((int)Mesh.ArrayType.Max);
		arrays[(int)Mesh.ArrayType.Vertex] = vertices.ToArray();
		arrays[(int)Mesh.ArrayType.Normal] = normals.ToArray();
		arrays[(int)Mesh.ArrayType.TexUV] = uvs.ToArray();
		arrays[(int)Mesh.ArrayType.Color] = colors.ToArray();
		arrays[(int)Mesh.ArrayType.Index] = indices.ToArray();

		var mesh = new ArrayMesh();
		mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
		return mesh;
	}
}
