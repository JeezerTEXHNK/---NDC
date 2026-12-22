namespace MilitaryRP;

/// <summary>
/// A firearm built from an entry in config/weapons.json, on top of the engine's BaseCombatWeapon
/// (which already does shooting, spread, reloading, ammo, sounds and hit registration).
///
/// The host creates it with <see cref="Create"/>, fills every property from the config and then
/// network-spawns it, so clients receive the host's numbers and never read their own copy of the config.
/// </summary>
[Title( "Military Weapon" ), Category( "Military RP" ), Icon( "gps_fixed" )]
public sealed partial class MilitaryWeapon : BaseCombatWeapon
{
	/// <summary>
	/// Id from config/weapons.json.
	/// </summary>
	[Property] public string WeaponId { get; set; }

	public WeaponDefinition Definition => WeaponCatalog.Get( WeaponId );

	/// <summary>
	/// Host only: spawn this weapon straight into a player's inventory.
	/// Returns null if the inventory refused it (slot taken, already has it).
	/// </summary>
	public static MilitaryWeapon Create( WeaponDefinition def, BaseInventoryComponent inventory )
	{
		if ( !Networking.IsHost || def is null || !inventory.IsValid() ) return null;

		var go = new GameObject( inventory.GameObject, false, $"weapon_{def.Id}" );
		var weapon = go.AddComponent<MilitaryWeapon>();
		weapon.Configure( def );
		weapon.ApplyPerks( inventory.GetComponent<Soldier>() );

		go.NetworkSpawn( false, inventory.Network.Owner );

		// Slots in the config start at 1, the inventory counts from 0.
		if ( !inventory.Add( weapon, def.Slot - 1 ) && !inventory.Add( weapon ) )
		{
			go.Destroy();
			return null;
		}

		return weapon;
	}

	void Configure( WeaponDefinition def )
	{
		WeaponId = def.Id;
		DisplayName = def.Name ?? def.Id;
		PreferredSlot = def.Slot - 1;
		Value = def.Slot;

		WorldModelPrefab = string.IsNullOrEmpty( def.WorldModel ) ? null : GameObject.GetPrefab( def.WorldModel );
		FirstPersonOffset = def.FirstPersonOffset is { Count: 3 } o
			? new Vector3( o[0], o[1], o[2] )
			: DefaultFirstPersonOffset( def.HoldType );
		HoldType = def.HoldType;

		HasModelPose = def.ModelOffset is { Count: 3 } || def.ModelAngles is { Count: 3 } || def.ModelScale > 0;
		ModelOffset = def.ModelOffset is { Count: 3 } mo ? new Vector3( mo[0], mo[1], mo[2] ) : Vector3.Zero;
		ModelAngles = def.ModelAngles is { Count: 3 } ma ? new Angles( ma[0], ma[1], ma[2] ) : Angles.Zero;
		ModelScale = def.ModelScale;

		if ( def.IsEquipment )
		{
			// Uses are the "magazine"; there is no reserve and no reloading, the armory refills it.
			UsesAmmo = def.ClipSize > 0;
			UsesClips = true;
			ClipMaxSize = Math.Max( def.ClipSize, 1 );
			StartingAmmo = 0;
			PrimaryAmmoType = null;

			PrimaryDelay = def.Kind == Equipment.Grenades
				? Math.Max( ExplosivesCatalog.Config.ThrowDelay, 0.3f )
				: Math.Max( def.Delay, 0.3f );
			SecondaryDelay = PrimaryDelay;
			PrimaryAutomatic = false;
			SecondaryAutomatic = false;
			DeployTime = def.DeployTime;
			AutoReload = false;
		}
		else
		{
			UsesAmmo = true;
			UsesClips = def.ClipSize > 0;
			ClipMaxSize = Math.Max( def.ClipSize, 1 );
			StartingAmmo = Math.Max( def.ReserveAmmo, 0 );
			PrimaryAmmoType = string.IsNullOrEmpty( def.AmmoType ) ? null : ResourceLibrary.Get<BaseAmmoResource>( def.AmmoType );

			PrimaryDelay = Math.Max( def.Delay, 0.03f );
			PrimaryAutomatic = def.Automatic;
			DeployTime = def.DeployTime;
			ReloadTime = def.ReloadTime;
			IncrementalReloading = def.IncrementalReload;
			AutoReload = true;
		}

		AttackSound = string.IsNullOrEmpty( def.AttackSound ) ? null : ResourceLibrary.Get<SoundEvent>( def.AttackSound );
		DryFireSound = string.IsNullOrEmpty( def.DryFireSound ) ? null : ResourceLibrary.Get<SoundEvent>( def.DryFireSound );

		Ballistics = new BallisticConfig
		{
			Damage = def.Damage,
			Pellets = Math.Max( def.Pellets, 1 ),
			Range = def.Range,
			Radius = 1,
			Force = def.Force,
			SpreadBase = new Vector2( def.Spread, def.Spread ),
			SpreadGrowth = new Vector2( def.SpreadGrowth, def.SpreadGrowth ),
			SpreadRecovery = def.SpreadRecovery,
		};

		UsableByNpcs = false;

		ConfigureExplosives( def );
	}

	/// <summary>
	/// The "spread" perk of whoever receives the weapon. Set before network spawn, so the owner
	/// (who simulates his own shots) gets the reduced spread.
	/// </summary>
	void ApplyPerks( Soldier soldier )
	{
		if ( IsEquipment ) return;

		var reduce = Math.Clamp( Perks.Value( soldier, "spread" ) / 100f, 0f, 0.9f );
		if ( reduce <= 0 ) return;

		var ballistics = Ballistics;
		ballistics.SpreadBase *= 1f - reduce;
		ballistics.SpreadGrowth *= 1f - reduce;
		Ballistics = ballistics;
	}

	// ---------- model pose (weapons.json ModelOffset / ModelAngles / ModelScale) ----------

	/// <summary>
	/// The config overrides where the model sits inside its prefab. Set by the host before network spawn.
	/// </summary>
	[Property] public bool HasModelPose { get; set; }
	[Property] public Vector3 ModelOffset { get; set; }
	[Property] public Angles ModelAngles { get; set; }
	[Property] public float ModelScale { get; set; }

	protected override void CreateWorldModel()
	{
		base.CreateWorldModel();
		ApplyModelPose( WorldModel );
	}

	/// <summary>
	/// Moves the model renderer inside a spawned world / first-person model.
	/// </summary>
	void ApplyModelPose( GameObject root )
	{
		if ( !HasModelPose || !root.IsValid() ) return;

		var model = root.GetComponentInChildren<BaseWeaponModel>( true )?.Renderer?.GameObject;
		if ( !model.IsValid() ) return;

		model.LocalPosition = ModelOffset;
		model.LocalRotation = ModelAngles.ToRotation();
		if ( ModelScale > 0 ) model.LocalScale = new Vector3( ModelScale, ModelScale, ModelScale );
	}

	/// <summary>
	/// Local preview for mrp_weapon_pose: changes this client's copy only.
	/// </summary>
	public void PreviewPose( Vector3 offset, Angles angles, float scale )
	{
		HasModelPose = true;
		ModelOffset = offset;
		ModelAngles = angles;
		ModelScale = scale;

		ApplyModelPose( WorldModel );
		if ( ViewModel.IsValid() ) ApplyModelPose( ViewModel );
	}

	/// <summary>
	/// Current pose of the model inside the world model (what the prefab or config gives).
	/// </summary>
	public (Vector3 Offset, Angles Angles, float Scale) CurrentPose()
	{
		var model = WorldModel?.GetComponentInChildren<BaseWeaponModel>( true )?.Renderer?.GameObject;
		if ( !model.IsValid() ) return (ModelOffset, ModelAngles, ModelScale);
		return (model.LocalPosition, model.LocalRotation.Angles(), model.LocalScale.x);
	}

	/// <summary>
	/// mrp_weapon_pose — shows where the model of the weapon in your hands sits.
	/// mrp_weapon_pose x y z [pitch yaw roll] [scale] — tries another pose on your own screen only and
	/// prints the line to paste into the weapon's entry in weapons.json.
	/// </summary>
	[ConCmd( "mrp_weapon_pose" )]
	public static void PoseCmd( string x = "", string y = "0", string z = "0", string pitch = "0", string yaw = "0", string roll = "0", string scale = "" )
	{
		var weapon = Soldier.Local?.GetComponent<BaseInventoryComponent>()?.ActiveItem as MilitaryWeapon;
		if ( !weapon.IsValid() )
		{
			Notify.Local( "Возьмите оружие в руки" );
			return;
		}

		var current = weapon.CurrentPose();

		if ( !string.IsNullOrWhiteSpace( x ) )
		{
			var offset = new Vector3( Num( x ), Num( y ), Num( z ) );
			var angles = new Angles( Num( pitch ), Num( yaw ), Num( roll ) );
			var size = string.IsNullOrWhiteSpace( scale ) ? current.Scale : Num( scale );
			weapon.PreviewPose( offset, angles, size );
			current = (offset, angles, size);
		}

		var line = $"\"ModelOffset\": [{F( current.Offset.x )}, {F( current.Offset.y )}, {F( current.Offset.z )}], "
			+ $"\"ModelAngles\": [{F( current.Angles.pitch )}, {F( current.Angles.yaw )}, {F( current.Angles.roll )}], "
			+ $"\"ModelScale\": {F( current.Scale )}";

		Log.Info( $"[MilitaryRP] {weapon.WeaponId}: {line}" );
		Notify.Local( $"{weapon.WeaponId}: {line}" );
	}

	static float Num( string text )
		=> float.TryParse( text?.Replace( ',', '.' ), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var value ) ? value : 0f;

	static string F( float value ) => value.ToString( "0.###", System.Globalization.CultureInfo.InvariantCulture );

	/// <summary>
	/// First person: where the gun model sits relative to the camera (forward, left, up).
	/// </summary>
	[Property] public Vector3 FirstPersonOffset { get; set; } = new( 20f, -8f, -9f );

	static Vector3 DefaultFirstPersonOffset( string holdType ) => holdType switch
	{
		"pistol" or "pistol_two_handed" => new Vector3( 16f, -6f, -7f ),
		_ => new Vector3( 20f, -8f, -9f ),
	};

	/// <summary>
	/// First-person model. Animated arms need source art that isn't shipped with s&amp;box, so the
	/// weapon's own world model is shown in front of the camera instead. The engine pins
	/// <see cref="BaseCombatWeapon.ViewModel"/> to the view every frame and takes muzzle effects from it.
	/// </summary>
	protected override void CreateViewModel()
	{
		// Bots and NPC soldiers belong to the host, but the view is his own: no guns of theirs in it.
		if ( HolderSoldier is { IsBot: true } ) return;

		if ( ViewModelPrefab is not null )
		{
			base.CreateViewModel();
			return;
		}

		if ( ViewModel.IsValid() || WorldModelPrefab is null ) return;
		if ( IsProxy || Holder is not PlayerController ) return;

		var root = new GameObject( GameObject, false, "First Person" );
		root.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked | GameObjectFlags.Absolute;
		root.Tags.Add( "firstperson", "viewmodel" );

		var gun = WorldModelPrefab.Clone( new CloneConfig
		{
			Parent = root,
			StartEnabled = true,
			Transform = new Transform( FirstPersonOffset ),
		} );
		gun.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;

		foreach ( var renderer in gun.GetComponentsInChildren<ModelRenderer>( true ) )
			renderer.RenderType = ModelRenderer.ShadowRenderType.Off;

		ApplyModelPose( gun );
		MeasureSights( gun );

		root.Enabled = true;
		ViewModel = root;
	}

	/// <summary>
	/// The soldier carrying this weapon, if any.
	/// </summary>
	public SoldierHealth HolderHealth => Holder?.GameObject?.GetComponent<SoldierHealth>();

	/// <summary>
	/// One weapon of each kind. (The engine's own duplicate check compares prefabs, and our weapons aren't prefabs.)
	/// </summary>
	protected override bool OnAdding( BaseInventoryComponent inventory )
	{
		return !inventory.Items.OfType<MilitaryWeapon>().Any( x => x != this && x.WeaponId == WeaponId );
	}

	/// <summary>
	/// The soldier carrying this weapon, if any.
	/// </summary>
	public Soldier HolderSoldier => Holder?.GameObject?.GetComponent<Soldier>();

	/// <summary>
	/// Medkit, ammo pack, handcuffs: no bullets, the attack buttons use it on someone.
	/// </summary>
	public bool IsEquipment => Definition?.IsEquipment ?? false;

	/// <summary>
	/// Rocket launcher: a firearm whose shots are rockets.
	/// </summary>
	public bool IsLauncher => Definition?.IsLauncher ?? false;

	/// <summary>
	/// Equipment kind from the config ("grenades", "c4", ...), empty for firearms.
	/// </summary>
	public string Kind => Definition?.Kind ?? "";

	/// <summary>
	/// Uses left, or -1 when unlimited.
	/// </summary>
	public int UsesLeft => IsEquipment && UsesAmmo ? Clip1 : -1;

	/// <summary>
	/// Sitting inside a vehicle: no shooting. Open seats (the back of a pickup) are fine.
	/// </summary>
	bool IsInsideVehicle => VehicleSeat.Of( HolderSoldier ) is { AllowWeapons: false };

	public override bool CanPrimaryAttack()
	{
		if ( IsInsideVehicle ) return false;
		if ( HolderHealth is { IsDead: true } ) return false;
		if ( HolderSoldier is { IsRestrained: true } ) return false;
		return base.CanPrimaryAttack();
	}

	public override bool CanSecondaryAttack()
	{
		if ( IsInsideVehicle ) return false;
		if ( !IsEquipment ) return base.CanSecondaryAttack();
		if ( HolderHealth is { IsDead: true } ) return false;
		if ( HolderSoldier is { IsRestrained: true } ) return false;
		if ( NextSecondaryFire > 0 ) return false;

		return Kind switch
		{
			// ПКМ zooms while held, it isn't a "shot".
			Equipment.Binoculars => false,

			// The detonator and taking a wire down work with no charges left in the bag.
			Equipment.C4 or Equipment.Tripwire => true,

			_ => HasPrimaryAmmo(),
		};
	}

	public override bool CanReload() => !IsEquipment && base.CanReload();

	public override void PrimaryAttack()
	{
		if ( IsLauncher )
		{
			FireRocket();
			return;
		}

		if ( !IsEquipment )
		{
			base.PrimaryAttack();
			AddRecoil();
			return;
		}

		switch ( Kind )
		{
			case Equipment.Grenades: ThrowGrenade( false ); break;
			case Equipment.C4:
			case Equipment.Tripwire: PlaceCharge(); break;
			case Equipment.Binoculars: MarkTarget(); break;
			case Equipment.RepairKit: RepairVehicle(); break;
			default: UseEquipment( false ); break;
		}
	}

	public override void SecondaryAttack()
	{
		if ( !IsEquipment ) return;

		switch ( Kind )
		{
			case Equipment.Grenades: ThrowGrenade( true ); break;
			case Equipment.C4: RequestDetonate(); break;
			case Equipment.Tripwire: RequestRemovePlaced(); break;
			case Equipment.Binoculars: break;
			case Equipment.RepairKit: break;
			default: UseEquipment( true ); break;
		}
	}

	// ---------- equipment ----------

	/// <summary>
	/// Owning client: find who we're looking at and ask the host to use the item on him.
	/// </summary>
	void UseEquipment( bool secondary )
	{
		var def = Definition;
		var user = HolderSoldier;
		if ( def is null || !user.IsValid() ) return;

		Soldier target;
		if ( Equipment.TargetsSelf( def.Kind, secondary ) )
		{
			target = user;
		}
		else
		{
			target = FindTarget( def.UseRange );
			if ( !target.IsValid() )
			{
				Notify.Local( "Наведитесь на бойца рядом" );
				return;
			}
		}

		RequestUse( target.CharacterNumber, secondary );
	}

	/// <summary>
	/// The soldier under the crosshair within <paramref name="range"/>, ignoring our own body.
	/// </summary>
	Soldier FindTarget( float range )
	{
		var tr = Scene.Trace.Ray( AimRay, range )
			.IgnoreGameObjectHierarchy( Holder?.GameObject ?? GameObject )
			.WithoutTags( "trigger", "playerclip" )
			.Radius( 6 )
			.UseHitboxes()
			.Run();

		return tr.Hit ? tr.GameObject?.Root?.GetComponent<Soldier>() : null;
	}

	/// <summary>
	/// Owning client: the repair kit works on the vehicle under the crosshair.
	/// </summary>
	void RepairVehicle()
	{
		var range = Definition?.UseRange ?? 120f;
		var tr = Scene.Trace.Ray( AimRay, range )
			.IgnoreGameObjectHierarchy( Holder?.GameObject ?? GameObject )
			.WithoutTags( "trigger", "playerclip" )
			.Radius( 6 )
			.Run();

		var vehicle = tr.Hit ? tr.GameObject?.GetComponentInParent<Vehicle>() : null;
		if ( !vehicle.IsValid() )
		{
			Notify.Local( "Наведитесь на технику рядом" );
			return;
		}

		RequestRepair( vehicle );
	}

	[Rpc.Host]
	void RequestRepair( Vehicle vehicle )
	{
		if ( Rpc.Caller != Network.Owner || Kind != Equipment.RepairKit ) return;
		if ( _sinceHostUse < PrimaryDelay * 0.7f ) return;
		_sinceHostUse = 0;

		var user = HolderSoldier;
		if ( !user.IsValid() || HolderHealth is { IsDead: true } || user.IsRestrained ) return;
		if ( !vehicle.IsValid() || (UsesAmmo && Clip1 <= 0) ) return;

		// Measured to the middle of the vehicle, so allow for its length.
		if ( vehicle.WorldPosition.Distance( user.WorldPosition ) > Definition.UseRange + 220f )
		{
			Notify.Send( Rpc.Caller, "Слишком далеко" );
			return;
		}

		if ( vehicle.RepairWithKit( user, Definition.Amount ) && UsesAmmo )
			Clip1 = Math.Max( 0, Clip1 - 1 );
	}

	TimeSince _sinceHostUse = 10;

	[Rpc.Host]
	void RequestUse( int targetNumber, bool secondary )
	{
		// Only the soldier who carries the item may use it.
		if ( Rpc.Caller != Network.Owner ) return;
		if ( _sinceHostUse < PrimaryDelay * 0.7f ) return;
		_sinceHostUse = 0;

		var user = HolderSoldier;
		if ( !user.IsValid() || HolderHealth is { IsDead: true } || user.IsRestrained ) return;
		if ( UsesAmmo && Clip1 <= 0 ) return;

		var def = Definition;
		var target = Soldier.FindByNumber( targetNumber );
		if ( def is null || !target.IsValid() ) return;

		if ( target != user && target.WorldPosition.Distance( user.WorldPosition ) > def.UseRange + 80f )
		{
			Notify.Send( Rpc.Caller, "Слишком далеко" );
			return;
		}

		if ( Equipment.Use( def, user, target, secondary ) && UsesAmmo )
			Clip1 = Math.Max( 0, Clip1 - 1 );
	}

	/// <summary>
	/// Players are hit through their hitboxes (so the head can be told apart), not through the
	/// movement capsule around them. Dead soldiers' bodies are ignored.
	/// </summary>
	protected override SceneTrace BulletTrace( Ray ray, float distance, float radius )
	{
		return Scene.Trace.Ray( ray, distance )
			.IgnoreGameObjectHierarchy( Holder?.GameObject ?? GameObject )
			.WithoutTags( GameManager.PlayerColliderTag, SoldierHealth.DeadTag, "trigger", "playerclip" )
			.Radius( radius )
			.UseHitboxes();
	}

	// Host-side fire-rate check: a small bucket of shots that refills at the weapon's fire rate,
	// so packets bunched up by lag still pass but a rapid-fire hack does not.
	float _shotBudget = 3;
	TimeSince _sinceLastClaim;

	/// <summary>
	/// The owning client reports its own hits. The host refuses reports that this weapon can't produce:
	/// more damage than configured, too many pellets, firing faster than the weapon can,
	/// shooting from far away from the player, hitting beyond the weapon's range, or shooting while dead.
	/// Limits are generous so lag doesn't eat honest shots.
	/// </summary>
	protected override bool OnValidateShotClaim( in ShotClaim claim )
	{
		var holder = Holder?.GameObject;
		if ( holder is null ) return false;

		if ( HolderHealth is { IsDead: true } ) return false;

		if ( claim.Damage > Ballistics.Damage + 0.01f ) return Reject( "damage" );
		if ( claim.Pellets.Length > Ballistics.Pellets ) return Reject( "pellets" );

		_shotBudget = Math.Min( _shotBudget + (float)_sinceLastClaim / Math.Max( PrimaryDelay, 0.03f ), 3f );
		_sinceLastClaim = 0;
		if ( _shotBudget < 0.9f ) return Reject( "fire rate" );
		_shotBudget -= 1;

		var holderPos = holder.WorldPosition;
		foreach ( var pellet in claim.Pellets )
		{
			if ( pellet.Origin.Distance( holderPos ) > 200f ) return Reject( "origin" );
			if ( pellet.Origin.Distance( pellet.Position ) > Ballistics.Range + 64f ) return Reject( "range" );
		}

		return true;
	}

	bool Reject( string why )
	{
		Log.Warning( $"[MilitaryRP] Shot from {Network.Owner?.DisplayName} rejected ({why}), weapon {WeaponId}" );
		return false;
	}

	public override void DrawCrosshair( Painter painter, Vector2 center )
	{
		using var scope = painter.Scope();

		// Binoculars draw their own reticle (HUD).
		if ( IsZoomed || IsScoped ) return;

		if ( IsEquipment )
		{
			// A ring: "use on someone", not "shoot".
			painter.Fill = Color.Transparent;
			painter.Stroke = new Stroke( CanPrimaryAttack() ? CrosshairCanShoot : CrosshairNoShoot, 1.5f );
			painter.Circle( center, 6f );
			return;
		}

		painter.Fill = CanPrimaryAttack() ? CrosshairCanShoot : CrosshairNoShoot;
		painter.Stroke = Stroke.None;
		painter.Circle( center, 2.5f );
	}
}
