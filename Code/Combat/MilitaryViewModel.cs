namespace MilitaryRP;

/// <summary>
/// First-person weapon model (arms + gun) shown only to the player holding the weapon.
/// The engine spawns it from the weapon's ViewModelPrefab and pins it to the camera; this adds the
/// animation parameters the weapon animation graphs expect (empty magazine, reload length, shotgun shells).
/// </summary>
[Title( "Military View Model" ), Category( "Military RP" ), Icon( "back_hand" )]
public sealed class MilitaryViewModel : BaseWeaponModel
{
	BaseCombatWeapon Weapon => GetComponentInParent<BaseCombatWeapon>();

	protected override void OnStart()
	{
		// No shadows from the floating first-person arms.
		foreach ( var renderer in GetComponentsInChildren<ModelRenderer>() )
			renderer.RenderType = ModelRenderer.ShadowRenderType.Off;
	}

	void SetEmpty()
	{
		if ( Renderer?.Animation.Graph is null ) return;
		Renderer.Animation.Parameters.TrySet( "b_empty", Weapon?.Clip1 == 0 );
	}

	public override void OnAttack( Vector3? hitPoint = null, Vector3? origin = null )
	{
		SetEmpty();
		base.OnAttack( hitPoint, origin );
	}

	public override void OnReloadStart()
	{
		SetEmpty();

		if ( Renderer?.Animation.Graph is not null && Weapon is { } weapon )
		{
			var duration = weapon.IncrementalReloading && weapon.ReloadStartTime > 0f ? weapon.ReloadStartTime : weapon.ReloadTime;
			Renderer.Animation.Parameters.TrySet( "reload_duration", duration );
		}

		base.OnReloadStart();
	}

	public override void OnIncrementalReload()
	{
		if ( Renderer?.Animation.Graph is null ) return;

		if ( Weapon is { } weapon )
			Renderer.Animation.Parameters.TrySet( "reload_duration", weapon.ReloadTime );

		Renderer.Animation.Parameters.TryTrigger( "b_reloading_shell" );
	}

	public override void OnReloadCancel()
	{
		Renderer?.Animation.Parameters.TryTrigger( "b_reload_cancel" );
	}
}
