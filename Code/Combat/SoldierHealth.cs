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

		var combat = WeaponCatalog.Combat;
		var attacker = damage.Attacker?.GetComponent<Soldier>();

		if ( !combat.FriendlyFire && attacker.IsValid() && attacker != Soldier && attacker.UnitId == Soldier?.UnitId )
			return;

		var amount = damage.Damage;
		if ( damage.Tags is not null && damage.Tags.Has( "head" ) )
			amount *= combat.HeadshotMultiplier;

		if ( amount <= 0 ) return;

		Health = Math.Max( 0f, Health - amount );

		if ( Health <= 0 )
		{
			var weaponName = damage.Weapon?.GetComponent<BaseInventoryItem>()?.DisplayName;
			Die( attacker, weaponName );
		}
	}

	/// <summary>
	/// Host only.
	/// </summary>
	public void Die( Soldier killer = null, string cause = null )
	{
		if ( !Networking.IsHost || IsDead ) return;

		var victim = Soldier;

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

		MaxHealth = WeaponCatalog.Combat.MaxHealth;
		Health = MaxHealth;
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
