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

	/// <summary>
	/// Where the plain weapon model sits in front of the camera when the arms can't be animated
	/// (forward, left, up).
	/// </summary>
	static readonly Vector3 StaticOffset = new( 20f, -8f, -9f );

	TimeSince _sinceStart;
	GameObject _static;
	static bool _warned;

	protected override void OnStart()
	{
		_sinceStart = 0;

		// No shadows from the floating first-person arms.
		foreach ( var renderer in GetComponentsInChildren<ModelRenderer>() )
			renderer.RenderType = ModelRenderer.ShadowRenderType.Off;
	}

	protected override void OnUpdate()
	{
		if ( _static.IsValid() || _sinceStart < 0.5f ) return;

		// Arms and gun are only usable while their animation graph runs: without it the model
		// stays in its raw pose (gun pointing up, arms out of view).
		var animated = Renderer.IsValid() && Renderer.Animation.Graph is not null && Renderer.Animation.IsValid;
		if ( !animated ) UseStaticModel();
	}

	/// <summary>
	/// Fallback: hide the arms and show the weapon's world model in front of the camera instead.
	/// </summary>
	void UseStaticModel()
	{
		var prefab = Weapon?.WorldModelPrefab;
		if ( prefab is null ) return;

		if ( !_warned )
		{
			_warned = true;
			Log.Warning( "[MilitaryRP] First-person weapon animations didn't load, showing the plain weapon model instead. Check the console for .anim / .ag errors." );
		}

		foreach ( var renderer in GetComponentsInChildren<SkinnedModelRenderer>() )
			renderer.Enabled = false;

		_static = prefab.Clone( new CloneConfig
		{
			Parent = GameObject,
			StartEnabled = true,
			Transform = new Transform( StaticOffset ),
		} );
		_static.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;

		// Muzzle flash and brass come from the visible model now.
		if ( _static.GetComponentInChildren<BaseWeaponModel>() is { } model )
		{
			MuzzleGameObject = model.MuzzleGameObject;
			ShellEjectGameObject = model.ShellEjectGameObject;
			model.Enabled = false;
		}

		foreach ( var renderer in _static.GetComponentsInChildren<ModelRenderer>() )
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
