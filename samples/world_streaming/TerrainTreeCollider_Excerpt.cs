using Godot;
using System;
using System.Collections.Generic;

/// <summary>
/// Excerpt from TerrainTreeCollider demonstrating how Terrain3D MultiMesh instanced
/// foliage (which renders without per-tree physics bodies) receives bounded, pooled
/// StaticBody3D / CylinderShape3D trunk colliders around the active player/camera.
///
/// Key Techniques Highlighted:
///   1. Poll-interval + movement-threshold throttling in _PhysicsProcess
///   2. Region + 32x32 cell spatial culling against Terrain3D instance dictionaries
///   3. Bounded object pool (MaxActiveColliders) sorted by squared distance
///   4. Dirty-checked CylinderShape3D dimension updates to minimize physics server churn
/// </summary>
[GlobalClass]
public partial class TerrainTreeColliderExcerpt : Node3D
{
	private const int CellVertexSize = 32;

	private static readonly (string Pattern, float Radius, float Height)[] DefaultTrunkSpecs =
	{
		("tree_spruce", 0.397f, 12.0f),
		("tree_pine", 0.397f, 8.2f),
		("tree_oak", 0.529f, 4.6f),
		("tree_dead_tree", 0.344f, 3.4f),
		("tree_cherry", 0.225f, 2.9f),
		("tree_bush", 0.0f, 0.0f),
	};

	private readonly struct TrunkSpec
	{
		public readonly float Radius;
		public readonly float Height;
		public readonly bool Enabled;

		public TrunkSpec(float radius, float height)
		{
			Radius = radius;
			Height = height;
			Enabled = radius > 0.0f && height > 0.0f;
		}
	}

	private readonly struct ColliderCandidate
	{
		public readonly Transform3D WorldTransform;
		public readonly float Radius;
		public readonly float Height;
		public readonly float DistSq;

		public ColliderCandidate(Transform3D worldTransform, float radius, float height, float distSq)
		{
			WorldTransform = worldTransform;
			Radius = radius;
			Height = height;
			DistSq = distSq;
		}
	}

	private sealed class PooledCollider
	{
		public readonly StaticBody3D Body;
		public readonly CollisionShape3D ShapeNode;
		public readonly CylinderShape3D Cylinder;
		public float LastRadius = -1.0f;
		public float LastHeight = -1.0f;
		public bool Active;

		public PooledCollider(StaticBody3D body, CollisionShape3D shapeNode, CylinderShape3D cylinder)
		{
			Body = body;
			ShapeNode = shapeNode;
			Cylinder = cylinder;
		}
	}

	[Export] public float ActivationRadius { get; set; } = 30.0f;
	[Export] public float UpdateMoveThreshold { get; set; } = 2.0f;
	[Export] public float PollIntervalSeconds { get; set; } = 0.2f;
	[Export] public uint CollisionLayer { get; set; } = 1;
	[Export] public uint CollisionMask { get; set; } = 1;
	[Export] public int MaxActiveColliders { get; set; } = 128;

	private readonly Dictionary<long, TrunkSpec> _meshSpecs = new();
	private readonly List<ColliderCandidate> _candidates = new();
	private readonly List<PooledCollider> _pool = new();

	private Node3D _terrain;
	private GodotObject _terrainData;
	private bool _hasRefreshed;
	private Vector3 _lastRefreshTargetPos;
	private float _pollTimer;

	/// <summary>
	/// Throttles spatial queries by both PollIntervalSeconds and UpdateMoveThreshold
	/// so static/slow-moving players incur near-zero physics update overhead.
	/// </summary>
	protected bool ShouldRefreshForTarget(Vector3 targetPos, double delta)
	{
		_pollTimer += (float)delta;
		if (_hasRefreshed && _pollTimer < PollIntervalSeconds)
			return false;

		_pollTimer = 0.0f;
		if (_hasRefreshed)
		{
			float dx = targetPos.X - _lastRefreshTargetPos.X;
			float dz = targetPos.Z - _lastRefreshTargetPos.Z;
			if (dx * dx + dz * dz < UpdateMoveThreshold * UpdateMoveThreshold)
				return false;
		}

		return true;
	}

	/// <summary>
	/// Queries only Terrain3D regions and 32x32 vertex cells overlapping ActivationRadius,
	/// then caps active colliders to the nearest MaxActiveColliders instances.
	/// </summary>
	protected void RefreshAround(Vector3 targetPos)
	{
		_lastRefreshTargetPos = targetPos;
		_hasRefreshed = true;
		_candidates.Clear();

		if (_meshSpecs.Count == 0 || ActivationRadius <= 0.0f || MaxActiveColliders <= 0)
		{
			ApplyPool(0);
			return;
		}

		int regionSize = (int)_terrain.Get("region_size").AsInt64();
		float vertexSpacing = (float)_terrain.Get("vertex_spacing").AsDouble();
		if (regionSize <= 0 || vertexSpacing <= 0.0f)
		{
			ApplyPool(0);
			return;
		}

		float regionWorldSize = regionSize * vertexSpacing;
		float cellWorldSize = CellVertexSize * vertexSpacing;
		int cellsPerAxis = Math.Max(1, regionSize / CellVertexSize);

		Vector3 localTarget = _terrain.ToLocal(targetPos);
		Transform3D terrainGlobal = _terrain.GlobalTransform;
		float radiusSq = ActivationRadius * ActivationRadius;

		int minRx = Mathf.FloorToInt((localTarget.X - ActivationRadius) / regionWorldSize);
		int maxRx = Mathf.FloorToInt((localTarget.X + ActivationRadius) / regionWorldSize);
		int minRz = Mathf.FloorToInt((localTarget.Z - ActivationRadius) / regionWorldSize);
		int maxRz = Mathf.FloorToInt((localTarget.Z + ActivationRadius) / regionWorldSize);

		for (int rx = minRx; rx <= maxRx; rx++)
		{
			for (int rz = minRz; rz <= maxRz; rz++)
			{
				var regionLoc = new Vector2I(rx, rz);
				if (!_terrainData.Call("has_region", regionLoc).AsBool())
					continue;

				GodotObject region = _terrainData.Call("get_region", regionLoc).AsGodotObject();
				if (!IsInstanceValid(region) || region.Get("deleted").AsBool())
					continue;

				var instancesDict = region.Get("instances").AsGodotDictionary();
				if (instancesDict is null || instancesDict.Count == 0)
					continue;

				float regionVertexSpacing = (float)region.Get("vertex_spacing").AsDouble();
				float spacingRatio = regionVertexSpacing > 0.0001f ? vertexSpacing / regionVertexSpacing : 1.0f;
				Vector3 regionOrigin = new(rx * regionWorldSize, 0.0f, rz * regionWorldSize);

				int minCx = Math.Clamp(Mathf.FloorToInt((localTarget.X - regionOrigin.X - ActivationRadius) / cellWorldSize), 0, cellsPerAxis - 1);
				int maxCx = Math.Clamp(Mathf.FloorToInt((localTarget.X - regionOrigin.X + ActivationRadius) / cellWorldSize), 0, cellsPerAxis - 1);
				int minCz = Math.Clamp(Mathf.FloorToInt((localTarget.Z - regionOrigin.Z - ActivationRadius) / cellWorldSize), 0, cellsPerAxis - 1);
				int maxCz = Math.Clamp(Mathf.FloorToInt((localTarget.Z - regionOrigin.Z + ActivationRadius) / cellWorldSize), 0, cellsPerAxis - 1);

				foreach (var kvp in _meshSpecs)
				{
					if (!instancesDict.TryGetValue(Variant.From(kvp.Key), out Variant cellsVariant))
						continue;

					var cellsDict = cellsVariant.AsGodotDictionary();
					if (cellsDict is null || cellsDict.Count == 0)
						continue;

					TrunkSpec spec = kvp.Value;
					for (int cx = minCx; cx <= maxCx; cx++)
					{
						for (int cz = minCz; cz <= maxCz; cz++)
						{
							if (!cellsDict.TryGetValue(Variant.From(new Vector2I(cx, cz)), out Variant cellVariant))
								continue;

							var cellData = cellVariant.AsGodotArray();
							var transforms = cellData is { Count: > 0 } ? cellData[0].AsGodotArray() : null;
							if (transforms is null || transforms.Count == 0)
								continue;

							for (int i = 0; i < transforms.Count; i++)
							{
								Transform3D xform = transforms[i].AsTransform3D();
								Vector3 localPos = ResolveLocalInstancePosition(xform.Origin, regionOrigin, cx, cz, cellWorldSize, spacingRatio);
								Transform3D worldUnscaled = terrainGlobal * new Transform3D(xform.Basis.Orthonormalized(), localPos);
								worldUnscaled.Basis = worldUnscaled.Basis.Orthonormalized();

								float dx = worldUnscaled.Origin.X - targetPos.X;
								float dz = worldUnscaled.Origin.Z - targetPos.Z;
								float distSq = dx * dx + dz * dz;
								if (distSq > radiusSq)
									continue;

								float scaleXZ = MathF.Max(0.05f, MathF.Max(xform.Basis.Column0.Length(), xform.Basis.Column2.Length()));
								float scaleY = MathF.Max(0.05f, xform.Basis.Column1.Length());

								_candidates.Add(new ColliderCandidate(
									worldUnscaled,
									spec.Radius * scaleXZ,
									spec.Height * scaleY,
									distSq
								));
							}
						}
					}
				}
			}
		}

		if (_candidates.Count > MaxActiveColliders)
			_candidates.Sort((a, b) => a.DistSq.CompareTo(b.DistSq));

		ApplyPool(Math.Min(_candidates.Count, MaxActiveColliders));
	}

	private static Vector3 ResolveLocalInstancePosition(
		Vector3 rawOrigin,
		Vector3 regionOrigin,
		int cx,
		int cz,
		float cellWorldSize,
		float spacingRatio)
	{
		Vector3 scaled = new(rawOrigin.X * spacingRatio, rawOrigin.Y, rawOrigin.Z * spacingRatio);

		if ((cx != 0 || cz != 0) &&
			scaled.X >= -0.01f && scaled.X <= cellWorldSize + 0.01f &&
			scaled.Z >= -0.01f && scaled.Z <= cellWorldSize + 0.01f)
		{
			return regionOrigin + new Vector3(cx * cellWorldSize, 0.0f, cz * cellWorldSize) + scaled;
		}

		if (scaled.X < -0.01f || scaled.Z < -0.01f)
			return regionOrigin + new Vector3((cx + 0.5f) * cellWorldSize, 0.0f, (cz + 0.5f) * cellWorldSize) + scaled;

		return regionOrigin + scaled;
	}

	/// <summary>
	/// Reuses pooled StaticBody3D nodes instead of instantiating/freeing physics bodies every refresh.
	/// </summary>
	private void ApplyPool(int activeCount)
	{
		while (_pool.Count < activeCount)
			_pool.Add(CreatePoolEntry(_pool.Count));

		for (int i = 0; i < activeCount; i++)
		{
			ColliderCandidate candidate = _candidates[i];
			PooledCollider entry = _pool[i];

			entry.Body.GlobalTransform = candidate.WorldTransform;
			if (!entry.Active)
			{
				entry.Body.CollisionLayer = CollisionLayer;
				entry.Body.CollisionMask = CollisionMask;
				entry.ShapeNode.Disabled = false;
				entry.Active = true;
			}

			if (MathF.Abs(entry.LastRadius - candidate.Radius) > 0.001f ||
				MathF.Abs(entry.LastHeight - candidate.Height) > 0.001f)
			{
				entry.Cylinder.Radius = candidate.Radius;
				entry.Cylinder.Height = candidate.Height;
				entry.ShapeNode.Position = new Vector3(0.0f, candidate.Height * 0.5f, 0.0f);
				entry.LastRadius = candidate.Radius;
				entry.LastHeight = candidate.Height;
			}
		}

		for (int i = activeCount; i < _pool.Count; i++)
		{
			PooledCollider entry = _pool[i];
			if (entry.Active)
			{
				entry.ShapeNode.Disabled = true;
				entry.Body.CollisionLayer = 0;
				entry.Body.CollisionMask = 0;
				entry.Active = false;
			}
		}
	}

	private PooledCollider CreatePoolEntry(int index)
	{
		var cylinder = new CylinderShape3D { Radius = 0.4f, Height = 4.0f };
		var shapeNode = new CollisionShape3D
		{
			Name = "CollisionShape3D",
			Shape = cylinder,
			Position = new Vector3(0.0f, 2.0f, 0.0f),
			Disabled = true
		};
		var body = new StaticBody3D
		{
			Name = $"TreeCollider_{index}",
			TopLevel = true,
			CollisionLayer = 0,
			CollisionMask = 0
		};
		body.AddChild(shapeNode);
		AddChild(body);
		return new PooledCollider(body, shapeNode, cylinder);
	}
}
