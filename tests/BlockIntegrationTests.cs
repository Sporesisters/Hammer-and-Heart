using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Core.ECS;
using Core.ECS.Components;
using Core.Inputs;
using Core.Stats;
using Core.Stats.Types;
using Core.Systems;
using Core.Timing;
using Godot;

public partial class BlockIntegrationTests : Node3D
{
	private Entity _elaine = null!;
	private Entity _annabelle = null!;
	private Entity _robot = null!;
	private BlockComponent _block = null!;
	private CharacterBody3D _elaineBody = null!;
	private CharacterBody3D _annabelleBody = null!;
	private CharacterBody3D _robotBody = null!;

	public override async void _Ready()
	{
		try
		{
			await CheckSceneWiring();
			_elaine = CreateEntity("res://main/elaine.tscn");
			_annabelle = CreateEntity("res://main/annabelle.tscn");
			_robot = CreateEntity("res://main/robot_dummy.tscn");
			_elaineBody = _elaine.GetComponent<CharacterComponent>()!.Character!;
			_annabelleBody = _annabelle.GetComponent<CharacterComponent>()!.Character!;
			_robotBody = _robot.GetComponent<CharacterComponent>()!.Character!;
			_block = _elaine.GetComponent<BlockComponent>()!;
			_block.ProtectedEntity = _annabelle;
			_block.SetProcess(false);
			ResetPositions();
			await PhysicsFrames(2);

			await CheckInputRouting();
			await CheckMovement();
			CheckMeleeDefense();
			CheckAllyProtection();
			await CheckProjectile();

			GD.Print("Block integration tests passed.");
			TimerManager.ClearTimers();
			GetTree().Quit();
		}
		catch (Exception exception)
		{
			GD.PushError($"Block integration tests failed: {exception}");
			GetTree().Quit(1);
		}
	}

	private async Task CheckSceneWiring()
	{
		Node scene = GD.Load<PackedScene>("res://test_scene.tscn").Instantiate();
		scene.ProcessMode = ProcessModeEnum.Disabled;
		AddChild(scene);
		BlockComponent block = scene.GetNode<BlockComponent>("Elaine/BlockComponent");
		Assert(block.BlockIndicator is not null, "main scene retains block indicator reference");
		Assert(block.ProtectedEntity == scene.GetNode<Entity>("Annabelle"), "main scene retains protected entity reference");
		scene.QueueFree();
		await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
		TimerManager.ClearTimers();
	}

	private Entity CreateEntity(string path)
	{
		Entity entity = GD.Load<PackedScene>(path).Instantiate<Entity>();
		entity.Initialize(new EntityIdentitySpec());
		AddChild(entity);
		StatsComponent stats = entity.GetComponent<StatsComponent>()!;
		stats.DamageInvulnerabilitySeconds = 0f;
		stats.AddStats(new Dictionary<StatType, Stat>
		{
			[StatType.Health] = new ScaledStat(100, 0, 100),
			[StatType.Damage] = new ScaledStat(20, 0, 20),
			[StatType.MoveSpeed] = new LockedStat(6, 0, 6),
		});
		entity.GetComponent<MovementComponent>()?.SetPhysicsProcess(false);
		return entity;
	}

	private void ResetPositions()
	{
		_elaineBody.GlobalPosition = new Vector3(0, 2, 0);
		_elaineBody.Rotation = Vector3.Zero;
		_annabelleBody.GlobalPosition = new Vector3(0, 2, 1.5f);
		_robotBody.GlobalPosition = new Vector3(0, 2, -1.5f);
	}

	private static float Health(Entity entity) => entity.GetComponent<StatsComponent>()!
		.GetStat(StatType.Health)!.CurrentStatValue;

	private static void RestoreHealth(Entity entity) =>
		entity.GetComponent<StatsComponent>()!.GetStat(StatType.Health)!.CurrentStatValue = 100f;

	private void SetBlock(bool held, bool pressed = false) =>
		_block.ReceiveInput(new InputCommand(Vector2.Zero, false, false, blockHeld: held, blockJustPressed: pressed));

	private RobotAi Attack(Entity target)
	{
		RobotAi ai = new();
		AddChild(ai);
		ai.SetProcess(false);
		ai.BuildAi(_robot, new Godot.Collections.Array<Entity> { target }, attackRange: 4f);
		ai._Process(0.016);
		return ai;
	}

	private async Task CheckInputRouting()
	{
		Assert(InputMap.ActionHasEvent("block", new InputEventKey { PhysicalKeycode = Key.Shift }), "keyboard block binding");
		Assert(InputMap.ActionHasEvent("block", new InputEventJoypadButton { ButtonIndex = JoyButton.LeftStick }), "gamepad block binding");

		PlayerInputHandler handler = new();
		EntitySwapSystem swaps = new() { InputHandler = handler, UnitLeader = _elaine };
		AddChild(handler);
		AddChild(swaps);
		handler.SetProcess(false);
		swaps.SetPhysicsProcess(false);
		swaps.RegisterEntity(_elaine);
		swaps.RegisterEntity(_annabelle);

		Input.ActionPress("block");
		await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
		InputCommand command = handler.CollectInput();
		Assert(command.BlockHeld, "block action is held");
		Assert(command.BlockJustPressed, "block action is newly pressed");
		handler.DispatchInput();
		Assert(_block.IsBlocking && _block.IsParryWindowOpen, "switching scheme dispatches block to Elaine");
		Assert(_block.BlockIndicator is { Visible: true }, "block indicator is shown while blocking");
		swaps.SwapTo(_annabelle);
		Assert(!_block.IsBlocking && !_block.IsParryWindowOpen, "switching away clears defense");
		Assert(_block.BlockIndicator is { Visible: false }, "switching away hides block indicator");
		Input.ActionRelease("block");
		await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

		swaps.SetControlScheme(ControlScheme.TwoHeadedUnit, walkToFront: false);
		Input.ActionPress("block");
		await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
		handler.DispatchInput();
		Assert(_block.IsBlocking, "two-headed scheme dispatches block to Elaine");
		Input.ActionRelease("block");
		await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
		handler.DispatchInput();
		Assert(!_block.IsBlocking, "releasing block clears defense");
		Assert(_block.BlockIndicator is { Visible: false }, "releasing block hides indicator");

		swaps.QueueFree();
		handler.QueueFree();
	}

	private async Task CheckMovement()
	{
		MovementComponent elaineMovement = _elaine.GetComponent<MovementComponent>()!;
		MovementComponent annabelleMovement = _annabelle.GetComponent<MovementComponent>()!;
		InputCommand move = new(Vector2.Right, false, false);
		elaineMovement.ReceiveInput(move);
		annabelleMovement.ReceiveInput(move);
		elaineMovement.SetPhysicsProcess(true);
		annabelleMovement.SetPhysicsProcess(true);
		SetBlock(false);
		await PhysicsFrames(2);
		Assert(Mathf.IsEqualApprox(_elaineBody.Velocity.X, 6f), "normal movement speed");
		SetBlock(true);
		await PhysicsFrames(2);
		Assert(Mathf.IsEqualApprox(_elaineBody.Velocity.X, 3f), "blocking halves movement speed");
		Assert(Mathf.IsEqualApprox(_annabelleBody.Velocity.X, 6f), "movement without block component");
		SetBlock(false);
		await PhysicsFrames(2);
		Assert(Mathf.IsEqualApprox(_elaineBody.Velocity.X, 6f), "releasing block restores movement speed");
		elaineMovement.SetPhysicsProcess(false);
		annabelleMovement.SetPhysicsProcess(false);
		elaineMovement.ReceiveInput(InputCommand.Empty);
		annabelleMovement.ReceiveInput(InputCommand.Empty);
		ResetPositions();
	}

	private void CheckMeleeDefense()
	{
		SetBlock(false);
		RobotAi ai = Attack(_elaine);
		Assert(Health(_elaine) == 80f, "unblocked melee damage");
		ai.QueueFree();
		RestoreHealth(_elaine);

		SetBlock(true);
		ai = Attack(_elaine);
		Assert(Health(_elaine) == 90f, "frontal block damage reduction");
		ai.QueueFree();
		RestoreHealth(_elaine);

		_robotBody.GlobalPosition = new Vector3(0, 2, 1.5f);
		ai = Attack(_elaine);
		Assert(Health(_elaine) == 80f, "rear attacks bypass block");
		ai.QueueFree();
		RestoreHealth(_elaine);
		ResetPositions();

		SetBlock(true, true);
		ai = Attack(_elaine);
		Assert(Health(_elaine) == 100f && ai.IsStaggered, "parry cancels melee and staggers robot");
		ai._Process(0.25);
		Assert(Health(_elaine) == 100f && ai.IsStaggered, "stagger prevents another attack");
		ai._Process(2);
		Assert(!ai.IsStaggered, "stagger expires");
		ai.QueueFree();

		SetBlock(false);
		Assert(!_block.IsParryWindowOpen, "releasing block cancels parry");
		SetBlock(true, true);
		_block._Process(0.3);
		Assert(!_block.IsParryWindowOpen, "parry window expires while held");
	}

	private void CheckAllyProtection()
	{
		RestoreHealth(_elaine);
		RestoreHealth(_annabelle);
		SetBlock(true);
		RobotAi ai = Attack(_annabelle);
		Assert(Health(_annabelle) == 100f && Health(_elaine) == 90f, "block redirects reduced damage to Elaine");
		ai.QueueFree();

		RestoreHealth(_elaine);
		SetBlock(true, true);
		ai = Attack(_annabelle);
		Assert(Health(_annabelle) == 100f && Health(_elaine) == 100f && ai.IsStaggered, "parry protects ally and staggers attacker");
		ai.QueueFree();

		_annabelleBody.GlobalPosition = new Vector3(2f, 2, 1.5f);
		RestoreHealth(_annabelle);
		SetBlock(true);
		ai = Attack(_annabelle);
		Assert(Health(_annabelle) == 80f, "ally outside cover takes damage");
		ai.QueueFree();
		ResetPositions();
	}

	private async Task CheckProjectile()
	{
		RestoreHealth(_elaine);
		RestoreHealth(_robot);
		_robotBody.GlobalPosition = new Vector3(0, 2, -5);
		SetBlock(false);
		SetBlock(true);
		await PhysicsFrames(2);
		HostileProjectile shot = FireShot(Vector3.Back);
		await WaitForShot(shot);
		Assert(Mathf.IsEqualApprox(Health(_elaine), 92.5f), "blocking reduces projectile damage");

		RestoreHealth(_elaine);
		_annabelleBody.GlobalPosition = new Vector3(3, 2, 1.5f);
		_robotBody.GlobalPosition = new Vector3(0, 2, 5);
		await PhysicsFrames(2);
		shot = FireShot(Vector3.Forward);
		await WaitForShot(shot);
		Assert(Health(_elaine) == 85f, "rear projectile bypasses block");

		RestoreHealth(_elaine);
		RestoreHealth(_annabelle);
		_annabelleBody.GlobalPosition = new Vector3(0.9f, 2, 1.5f);
		_robotBody.GlobalPosition = new Vector3(0.9f, 2, -5);
		await PhysicsFrames(2);
		shot = FireShot(Vector3.Back);
		await WaitForShot(shot);
		Assert(Health(_annabelle) == 100f && Mathf.IsEqualApprox(Health(_elaine), 92.5f),
			"projectile aimed at covered ally redirects reduced damage to Elaine");

		RestoreHealth(_elaine);
		ResetPositions();
		_robotBody.GlobalPosition = new Vector3(0, 2, -5);
		SetBlock(true, true);
		await PhysicsFrames(2);

		shot = FireShot(Vector3.Back);
		bool reflected = false;
		for (int i = 0; i < 80 && IsInstanceValid(shot) && !shot.IsQueuedForDeletion(); i++)
		{
			await PhysicsFrames(1);
			if (IsInstanceValid(shot) && !shot.IsQueuedForDeletion() && shot.IsReflected)
			{
				reflected = true;
				Assert(shot.Velocity.Z < 0f, "reflected projectile reverses direction");
			}
		}

		Assert(reflected, "projectile parried");
		Assert(Health(_elaine) == 100f, "parried projectile deals no damage to Elaine");
		Assert(Health(_robot) == 85f, "reflected projectile returns to robot");
	}

	private HostileProjectile FireShot(Vector3 direction)
	{
		HostileProjectile shot = GD.Load<PackedScene>("res://main/hostile_projectile.tscn").Instantiate<HostileProjectile>();
		AddChild(shot);
		shot.Launch(_robot, _robotBody.GlobalPosition, direction);
		return shot;
	}

	private async Task WaitForShot(HostileProjectile shot)
	{
		for (int i = 0; i < 80 && IsInstanceValid(shot) && !shot.IsQueuedForDeletion(); i++)
			await PhysicsFrames(1);
		Assert(!IsInstanceValid(shot) || shot.IsQueuedForDeletion(), "projectile reaches a target");
	}

	private async Task PhysicsFrames(int count)
	{
		for (int i = 0; i < count; i++)
			await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
	}

	private static void Assert(bool condition, string description)
	{
		if (!condition) throw new InvalidOperationException(description);
	}
}
