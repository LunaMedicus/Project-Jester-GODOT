/// <summary>
/// Upper-body idle action state waiting for buffered attack input.
/// </summary>
public partial class ActionIdleState : BaseState
{
    public override void Enter()
    {
        Player.DebugLog("[ActionIdle] Enter");
    }

    public override void PhysicsUpdate(double delta)
    {
        if (Player.ConsumeAttackBuffer() && Player.CardScene != null)
        {
            Player.ChangeActionState(Player.StateAttack);
        }
    }
}
