using Core.ECS;
using Core.ECS.Components;
using Core.Utilities.Logging;
using Godot;
using Godot.Collections;

/// <summary>A straight hostile shot that can be blocked or sent back by Elaine.</summary>
public partial class HostileProjectile : Node3D
{
	[Export]
	public float Speed { get; set; } = 12f;

	[Export]
	public float Damage { get; set; } = 15f;

	[Export]
	public float Lifetime { get; set; } = 4f;

	[Export(PropertyHint.Layers3DPhysics)]
	public uint CollisionMask { get; set; } = 3;

	public Vector3 Velocity { get; private set; }
	public bool IsReflected { get; private set; }

	private readonly Array<Rid> _excludedBodies = [];
	private bool _launched;
	private float _timeRemaining;
	private Vector3 _sourcePosition;

	public void Launch(Entity shooter, Vector3 position, Vector3 direction)
	{
		if (direction.LengthSquared() < 0.0001f || Speed <= 0f)
		{
			LoggerService.Warning("[HostileProjectile] Cannot launch without a direction and positive speed.");
			QueueFree();
			return;
		}

		GlobalPosition = position;
		_sourcePosition = position;
		Velocity = direction.Normalized() * Speed;
		_timeRemaining = Lifetime;
		if (shooter.GetComponent<CharacterComponent>()?.Character is { } body)
			_excludedBodies.Add(body.GetRid());
		_launched = true;
	}

	public override void _PhysicsProcess(double delta)
	{
		if (!_launched) return;

		_timeRemaining -= (float)delta;
		if (_timeRemaining <= 0f)
		{
			QueueFree();
			return;
		}

		Vector3 next = GlobalPosition + Velocity * (float)delta;
		PhysicsRayQueryParameters3D query = PhysicsRayQueryParameters3D.Create(GlobalPosition, next, CollisionMask);
		query.Exclude = _excludedBodies;
		Dictionary hit = GetWorld3D().DirectSpaceState.IntersectRay(query);
		if (hit.Count == 0)
		{
			GlobalPosition = next;
			return;
		}

		Vector3 hitPosition = (Vector3)hit["position"];
		Node? body = hit["collider"].AsGodotObject() as Node;
		Entity? target = body?.GetParent()?.GetParent() as Entity;
		if (target is null)
		{
			QueueFree();
			return;
		}

		if (IsReflected)
		{
			if (target.IsRobot) Hammer.DamageRobot(target, Damage);
			QueueFree();
			return;
		}

		if (target.EntityIdentity.Type != EntityType.Player)
		{
			QueueFree();
			return;
		}

		BlockComponent? defender = BlockComponent.FindDefender(target, _sourcePosition);
		if (defender?.IsParryWindowOpen == true)
		{
			IsReflected = true;
			Velocity = -Velocity;
			_timeRemaining = Lifetime;
			_excludedBodies.Clear();
			Exclude(defender.Entity);
			Exclude(defender.ProtectedEntity);
			GlobalPosition = hitPosition + Velocity.Normalized() * 0.05f;
			LoggerService.Info("[HostileProjectile] Parried.");
			return;
		}

		Entity damageTarget = defender?.Entity ?? target;
		float amount = Damage * (defender?.BlockDamageMultiplier ?? 1f);
		damageTarget.GetComponent<StatsComponent>()?.ApplyDamage(amount);
		QueueFree();
	}

	private void Exclude(Entity? entity)
	{
		if (entity is not null && IsInstanceValid(entity)
			&& entity.GetComponent<CharacterComponent>()?.Character is { } body)
			_excludedBodies.Add(body.GetRid());
	}
}
