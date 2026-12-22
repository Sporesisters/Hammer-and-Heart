using Core.ECS;
using Core.ECS.Components;
using Godot;

/// <summary>Fires practice shots in the separate block/parry test scene.</summary>
public partial class BlockPractice : Node
{
	[Export]
	public PackedScene ProjectileScene { get; set; } = null!;

	private Entity _robot = null!;
	private Entity _elaine = null!;
	private float _timeUntilShot = 2f;

	public override void _Ready()
	{
		_robot = GetNode<Entity>("../RobotDummy");
		_elaine = GetNode<Entity>("../Elaine");
	}

	public override void _Process(double delta)
	{
		_timeUntilShot -= (float)delta;
		if (_timeUntilShot > 0f) return;
		_timeUntilShot = 3f;

		if (!IsInstanceValid(_robot) || _robot.IsQueuedForDeletion() || _robot.HasMeta(Hammer.DestroyingMeta)
			|| _elaine.IsDown
			|| _robot.GetComponent<CharacterComponent>()?.Character is not { } shooter
			|| _elaine.GetComponent<CharacterComponent>()?.Character is not { } target)
			return;

		HostileProjectile shot = ProjectileScene.Instantiate<HostileProjectile>();
		AddChild(shot);
		shot.Launch(_robot, shooter.GlobalPosition, target.GlobalPosition - shooter.GlobalPosition);
	}
}
