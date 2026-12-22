using Core.Inputs;
using Godot;

namespace Core.ECS.Components;

[GlobalClass]
public partial class BlockComponent : ComponentBase, IInputReceiver
{
	private const string DefenderGroup = "block_defenders";

	[Export(PropertyHint.Range, "0,2,0.01")]
	public float ParryWindowSeconds { get; set; } = 0.2f;

	[Export(PropertyHint.Range, "0,1,0.05")]
	public float BlockDamageMultiplier { get; set; } = 0.5f;

	[Export(PropertyHint.Range, "0,180,1")]
	public float BlockHalfAngleDegrees { get; set; } = 60f;

	[Export]
	public Entity? ProtectedEntity { get; set; }

	[Export]
	public Node3D? BlockIndicator { get; set; }

	[Export(PropertyHint.Range, "0,10,0.1")]
	public float ProtectionDistance { get; set; } = 3f;

	[Export(PropertyHint.Range, "0,5,0.1")]
	public float ProtectionHalfWidth { get; set; } = 1f;

	private float _parryTimeRemaining;

	public bool IsBlocking { get; private set; }
	public bool IsParryWindowOpen => IsBlocking && _parryTimeRemaining > 0f;

	public override void _EnterTree() => AddToGroup(DefenderGroup);

	public void ReceiveInput(InputCommand inputCommand)
	{
		IsBlocking = inputCommand.BlockHeld;
		if (BlockIndicator is not null)
			BlockIndicator.Visible = IsBlocking;

		if (!IsBlocking)
			_parryTimeRemaining = 0f;
		else if (inputCommand.BlockJustPressed)
			_parryTimeRemaining = ParryWindowSeconds;
	}

	public override void _Process(double delta)
	{
		_parryTimeRemaining = Mathf.Max(0f, _parryTimeRemaining - (float)delta);
	}

	public void ClearInput()
	{
		IsBlocking = false;
		_parryTimeRemaining = 0f;
		if (BlockIndicator is not null)
			BlockIndicator.Visible = false;
	}

	/// <summary>Finds a blocking defender facing the source, including a nearby protected ally.</summary>
	public static BlockComponent? FindDefender(Entity target, Vector3 sourcePosition)
	{
		if (!target.IsInsideTree() || target.IsDown) return null;

		if (target.GetComponent<BlockComponent>() is { } ownBlock && ownBlock.Faces(sourcePosition))
			return ownBlock;

		foreach (Node node in target.GetTree().GetNodesInGroup(DefenderGroup))
		{
			if (node is BlockComponent block && block.ProtectedEntity == target
				&& block.Faces(sourcePosition) && block.IsBehind(target))
				return block;
		}

		return null;
	}

	private bool Faces(Vector3 sourcePosition)
	{
		if (!IsBlocking || Entity is not { IsDown: false } entity
			|| entity.GetComponent<CharacterComponent>()?.Character is not { } body)
			return false;

		Vector3 forward = -body.GlobalBasis.Z;
		Vector3 toSource = sourcePosition - body.GlobalPosition;
		forward.Y = 0f;
		toSource.Y = 0f;
		return forward.LengthSquared() > 0.0001f && toSource.LengthSquared() > 0.0001f
			&& forward.Normalized().Dot(toSource.Normalized()) >= Mathf.Cos(Mathf.DegToRad(BlockHalfAngleDegrees));
	}

	private bool IsBehind(Entity target)
	{
		if (Entity?.GetComponent<CharacterComponent>()?.Character is not { } body
			|| target.GetComponent<CharacterComponent>()?.Character is not { } protectedBody)
			return false;

		Vector3 forward = -body.GlobalBasis.Z;
		Vector3 offset = protectedBody.GlobalPosition - body.GlobalPosition;
		forward.Y = 0f;
		offset.Y = 0f;
		if (forward.LengthSquared() < 0.0001f) return false;
		forward = forward.Normalized();
		float behind = -offset.Dot(forward);
		float sideways = (offset + forward * behind).Length();
		return behind > 0f && behind <= ProtectionDistance && sideways <= ProtectionHalfWidth;
	}
}
