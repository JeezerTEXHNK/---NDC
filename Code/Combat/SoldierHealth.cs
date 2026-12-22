namespace MilitaryRP;

/// <summary>
/// Health, death and respawn of a soldier. Sits on the player GameObject next to <see cref="Soldier"/>.
///
/// Only the host changes health (weapons deliver damage to the host, see MilitaryWeapon).
/// Death: the body is replaced by a ragdoll on every client, weapons are taken away and the player
/// can't move; after <see cref="CombatSettings.RespawnDelay"/> seconds he presses a key to respawn.
/// </summary>
[Title( "Soldier Health" ), Category( "Military RP" ), Icon( "favorite" )]
public sealed class SoldierHealth : Component, Component.IDamageable
{
	/// <summary>
	/// Tag put on dead players; bullets and presses ignore them.
	/// </summary>
	public const string DeadTag = "dead";

	[Sync( SyncFlags.FromHost )] public float Health { get; set; } = 100;
	[Sync( SyncFlags.FromHost )] public float MaxHealth { get; set; } = 100;
	[Sync( SyncFlags.FromHost ), Change( nameof( OnDeadChanged ) )] public bool IsDead { get; set; }

	/// <summary>
	/// "Убит: 0012 Иванов (Автомат M4A1)" — shown on the death screen.
	/// </summary>
	[Sync( SyncFlags.FromHost )] public string DeathText { get; set; }

	public Soldier Soldier => GetComponent<Soldier>();
	public PlayerController Controller => GetComponent<PlayerController>();
	public BaseInventoryComponent Inventory => GetComponent<BaseInventoryComponent>();

	/// <summary>
	/// Seconds until the respawn key works (on the owning client).
	/// </summary>
	public float RespawnSecondsLeft => IsDead ? Math.Max( 0f, _respawnAvailable.Relative ) : 0f;

	TimeUntil _respawnAvailable;
	TimeSince _sinceDeathHost;
	GameObject _ragdoll;

	// ---------- damage (host) ----------

	void IDamageable.OnDamage( in DamageInfo damage )
	{
		if ( !Networking.IsHost || IsDead ) return;

		// Sitting in a vehicle: armour stops everything, and blasts are passed on by the vehicle itself.
		if ( VehicleSeat.Of( Soldier ) is { } seat && !damage.Tags.Has( VehicleSeat.OccupantTag )
			&& (seat.Protected || damage.Tags.Has( Explosives.DamageTag )) ) return;

		var combat = WeaponCatalog.Combat;
		var attacker = damage.Attacker?.GetComponent<Soldier>();

		if ( !combat.FriendlyFire && attacker.IsValid() && attacker != Soldier && attacker.UnitId == Soldier?.UnitId )
			return;

		var amount = damage.Damage;

		// Where it hit: the head uses HeadshotMultiplier, the rest comes from character.json.
		// A blast hits the whole body: counted as the torso (the vest helps against it).
		var blast = damage.Tags.Has( Explosives.DamageTag );
		var part = blast ? BodyPart.Torso : BodyParts.Classify( damage, GameObject );
		var parts = CharacterCatalog.Config.BodyParts;
		amount *= part switch
		{
			BodyPart.Head => combat.HeadshotMultiplier,
			BodyPart.Arms => parts.Arms,
			BodyPart.Legs => parts.Legs,
			_ => parts.Torso,
		};

		// Attacker's "damage" perk, then the victim's armor and protection perks.
		if ( attacker.IsValid() && attacker != Soldier )
			amount *= 1f + Perks.Value( attacker, "damage" ) / 100f;

		if ( attacker is { IsNpc: true } && !blast ) amount *= NpcCatalog.Config.DamageShare;

		amount *= 1f - Perks.Protection( Soldier, part );

		if ( amount <= 0 ) return;

		Health = Math.Max( 0f, Health - amount );
		_sinceDamage = 0;
		GetComponent<NpcSoldier>()?.OnHurt( attacker );

		if ( Health <= 0 )
		{
			string cause;
			if ( damage.Tags.Has( Vehicle.RunOverTag ) )
			{
				cause = $"наезд, {damage.Weapon?.GetComponent<Vehicle>()?.Title}";
			}
			else if ( damage.Tags.Has( Parachute.FallTag ) )
			{
				cause = "падение с высоты";
			}
			else if ( blast )
			{
				var source = damage.Weapon?.GetComponent<BlastSource>()?.WeaponName ?? damage.Weapon?.GetComponent<Vehicle>()?.Title;
				cause = string.IsNullOrEmpty( source ) ? "взрыв" : $"{source}, взрыв";
			}
			else
			{
				var weaponName = damage.Weapon?.GetComponent<BaseInventoryItem>()?.DisplayName;
				cause = string.IsNullOrEmpty( weaponName ) ? BodyParts.Where( part ) : $"{weaponName}, {BodyParts.Where( part )}";
			}
			Die( attacker, cause );
		}
	}

	// ---------- regeneration (host) ----------

	TimeSince _sinceDamage;

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || IsDead ) return;

		var regen = CharacterCatalog.Config.Regen;
		if ( regen.Delay <= 0 || regen.PerSecond <= 0 || _sinceDamage < regen.Delay ) return;

		var limit = MaxHealth * Math.Clamp( regen.MaxFraction, 0f, 1f );
		if ( Health >= limit ) return;

		var speed = regen.PerSecond * (1f + Perks.Value( Soldier, "regen" ) / 100f);
		Health = Math.Min( limit, Health + speed * Time.Delta );
	}

	/// <summary>
	/// Host: max health follows the "health" perk. Raising it adds the difference to current health.
	/// </summary>
	public void RefreshMaxHealth()
	{
		if ( !Networking.IsHost ) return;

		var max = Perks.MaxHealth( Soldier );
		if ( MathF.Abs( max - MaxHealth ) < 0.01f ) return;

		if ( !IsDead ) Health = Math.Clamp( Health + Math.Max( 0f, max - MaxHealth ), 0f, max );
		MaxHealth = max;
	}

	/// <summary>
	/// Host only.
	/// </summary>
	public void Die( Soldier killer = null, string cause = null )
	{
		if ( !Networking.IsHost || IsDead ) return;

		var victim = Soldier;

		// The body falls out next to the vehicle.
		if ( VehicleSeat.Of( victim ) is { } seat ) seat.Eject( Controller );

		Health = 0;
		IsDead = true;
		_sinceDeathHost = 0;

		if ( killer.IsValid() && killer != victim )
			DeathText = $"Убит: {killer.NumberText} {killer.Nick}" + (string.IsNullOrEmpty( cause ) ? "" : $" ({cause})");
		else
			DeathText = string.IsNullOrEmpty( cause ) ? "Вы погибли" : cause;

		Log.Info( $"[MilitaryRP] {victim} погиб. {DeathText}" );

		Progression.OnDeath( victim, killer );
		victim.IsCuffed = false;

		Loadout.StripAll( victim );
		GameObject.Tags.Add( DeadTag );

		OnDiedEffects();
	}

	/// <summary>
	/// Host only. Brings the soldier back to life where he is; moving him is up to the caller.
	/// </summary>
	public void Revive()
	{
		if ( !Networking.IsHost ) return;

		MaxHealth = Perks.MaxHealth( Soldier );
		Health = MaxHealth;
		_sinceDamage = 0;
		DeathText = null;

		if ( !IsDead ) return;

		IsDead = false;
		GameObject.Tags.Remove( DeadTag );
		OnRevivedEffects();
	}

	/// <summary>
	/// Host only. Sets health, killing the soldier when it reaches zero.
	/// </summary>
	public void SetHealth( float value )
	{
		if ( !Networking.IsHost || IsDead ) return;

		// Losing health (mrp_hp) counts as damage for regeneration.
		if ( value < Health ) _sinceDamage = 0;

		Health = Math.Clamp( value, 0f, MaxHealth );
		if ( Health <= 0 ) Die( null, "Убит администрацией" );
	}

	// ---------- effects (every machine) ----------

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void OnDiedEffects()
	{
		GameObject.Tags.Add( DeadTag );

		var controller = Controller;
		if ( !controller.IsValid() ) return;

		if ( !Application.IsDedicatedServer && controller.Renderer.IsValid() )
		{
			_ragdoll?.Destroy();
			_ragdoll = controller.CreateRagdoll( $"Ragdoll - {Soldier?.Nick}" );
			_ragdoll.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		}

		if ( controller.Renderer.IsValid() )
			controller.Renderer.GameObject.Enabled = false;

		// The owner simulates his own movement: stop it.
		if ( !IsProxy )
		{
			controller.UseInputControls = false;
			controller.WishVelocity = Vector3.Zero;
		}
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void OnRevivedEffects()
	{
		GameObject.Tags.Remove( DeadTag );

		_ragdoll?.Destroy();
		_ragdoll = null;

		var controller = Controller;
		if ( !controller.IsValid() ) return;

		if ( controller.Renderer.IsValid() )
			controller.Renderer.GameObject.Enabled = true;

		// Bots are owned by the host but never take its input.
		if ( !IsProxy && Soldier is not { IsBot: true } )
			controller.UseInputControls = true;
	}

	void OnDeadChanged( bool wasDead, bool isDead )
	{
		if ( isDead )
			_respawnAvailable = WeaponCatalog.Combat.RespawnDelay;
	}

	protected override void OnDestroy()
	{
		_ragdoll?.Destroy();
		_ragdoll = null;
	}

	// ---------- respawn (owner → host) ----------

	protected override void OnUpdate()
	{
		if ( IsProxy || !IsDead ) return;

		// Bots get back up by themselves.
		if ( Soldier is { IsBot: true } )
		{
			// Operation enemies stay dead; NpcSoldier removes the body.
			if ( Soldier.IsNpc ) return;

			if ( Networking.IsHost && _sinceDeathHost >= WeaponCatalog.Combat.RespawnDelay )
				GameManager.Instance?.Respawn( Soldier );
			return;
		}

		if ( _respawnAvailable.Relative <= 0 && (Input.Pressed( "attack1" ) || Input.Pressed( "jump" )) )
			RequestRespawn();
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void RequestRespawn()
	{
		if ( !IsDead ) return;

		// A little slack for lag between the host and the client's timers.
		if ( _sinceDeathHost < WeaponCatalog.Combat.RespawnDelay - 0.5f ) return;

		GameManager.Instance?.Respawn( Soldier );
	}
}
