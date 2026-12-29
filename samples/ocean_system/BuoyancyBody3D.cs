using Godot;

public partial class BuoyancyBody3D : RigidBody3D
{
	[Export] public Vector3[] FloatProbes =
	[
		new Vector3(-0.7f, -0.15f, -0.7f),
		new Vector3(0.7f, -0.15f, -0.7f),
		new Vector3(-0.7f, -0.15f, 0.7f),
		new Vector3(0.7f, -0.15f, 0.7f)
	];

	[Export] public float BuoyancyForce = 18.0f;
	[Export] public float WaterLinearDrag = 2.2f;
	[Export] public float WaterAngularDrag = 2.6f;
	[Export] public float MaxSubmersionDepth = 1.6f;

	[Export] public bool EnableMooring = true;
	[Export] public float MooringMaxRadius = 4.0f;
	[Export] public float MooringStiffness = 10.0f;
	[Export] public float MooringDamping = 3.0f;

	private Vector3 _mooringOrigin;

	public override void _Ready()
	{
		_mooringOrigin = GlobalPosition;
	}

	public override void _PhysicsProcess(double delta)
	{
		OceanController ocean = OceanController.Active;
		if (ocean == null || FloatProbes == null || FloatProbes.Length == 0)
		{
			return;
		}

		float perProbeScale = 1.0f / FloatProbes.Length;
		int submergedCount = 0;

		for (int i = 0; i < FloatProbes.Length; i++)
		{
			Vector3 worldProbe = ToGlobal(FloatProbes[i]);
			float waterY = ocean.SampleWaterHeight(new Vector2(worldProbe.X, worldProbe.Z));
			float depth = waterY - worldProbe.Y;
			if (depth <= 0.0f)
			{
				continue;
			}

			submergedCount++;
			float clampedDepth = Mathf.Min(depth, MaxSubmersionDepth);
			Vector3 offset = worldProbe - GlobalPosition;

			// Upward Archimedes lift proportional to submersion depth.
			Vector3 lift = Vector3.Up * (BuoyancyForce * clampedDepth * perProbeScale * Mass);
			ApplyForce(lift, offset);

			// Per-probe velocity damping prevents runaway wave bobbing.
			Vector3 pointVel = LinearVelocity + AngularVelocity.Cross(offset);
			Vector3 dragForce = -pointVel * (WaterLinearDrag * perProbeScale * Mass * Mathf.Clamp(clampedDepth + 0.35f, 0.0f, 1.4f));
			ApplyForce(dragForce, offset);
		}

		if (submergedCount > 0)
		{
			float submersionRatio = (float)submergedCount / FloatProbes.Length;
			ApplyTorque(-AngularVelocity * (WaterAngularDrag * Mass * submersionRatio));
		}

		if (EnableMooring)
		{
			Vector3 toAnchorXZ = new Vector3(_mooringOrigin.X - GlobalPosition.X, 0.0f, _mooringOrigin.Z - GlobalPosition.Z);
			float dist = toAnchorXZ.Length();
			if (dist > MooringMaxRadius)
			{
				Vector3 dir = toAnchorXZ / dist;
				float stretch = dist - MooringMaxRadius;
				Vector3 velXZ = new Vector3(LinearVelocity.X, 0.0f, LinearVelocity.Z);
				float radialVel = velXZ.Dot(dir);
				Vector3 tetherForce = dir * ((stretch * MooringStiffness - radialVel * MooringDamping) * Mass);
				ApplyCentralForce(tetherForce);
			}
		}
	}
}
