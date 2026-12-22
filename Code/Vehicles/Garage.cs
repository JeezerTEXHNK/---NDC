namespace MilitaryRP;

/// <summary>
/// Vehicle garage terminal. Press Use (E): a menu opens with the vehicles of config/vehicles.json.
/// Access rules, limits and free space are checked by the host. Place as many as needed in the scene.
/// </summary>
[Title( "Garage" ), Category( "Military RP" ), Icon( "garage" )]
public sealed class Garage : Component, Component.IPressable
{
	[Property] public string Title { get; set; } = "Гараж";

	/// <summary>
	/// Only offer these vehicle ids. Empty = every vehicle in the config.
	/// </summary>
	[Property] public List<string> VehicleIds { get; set; } = new();

	/// <summary>
	/// Where vehicles appear, relative to this object. The first free place is used.
	/// </summary>
	[Property] public List<Vector3> SpawnPoints { get; set; } = new() { new( 0, -350, 0 ) };

	/// <summary>
	/// Which way they face, degrees, relative to this object.
	/// </summary>
	[Property] public float SpawnYaw { get; set; } = -90;

	/// <summary>
	/// Vehicles this close can be put away or serviced here.
	/// </summary>
	[Property] public float ServiceRadius { get; set; } = 900;

	public const float MaxUseDistance = 200f;
	const float ActionCooldown = 0.5f;

	readonly Dictionary<Guid, RealTimeSince> _lastAction = new();

	/// <summary>
	/// Host only: when a player may take a vehicle type again after losing one ("number:vehicle").
	/// </summary>
	static readonly Dictionary<string, RealTimeUntil> _cooldowns = new();

	protected override void OnStart()
	{
		if ( GetComponent<Collider>() is not null ) return;

		var model = GetComponent<ModelRenderer>()?.Model;
		if ( model is null ) return;

		var bounds = model.Bounds;
		var box = AddComponent<BoxCollider>();
		box.Center = bounds.Center;
		box.Scale = bounds.Size;
		box.Static = true;
	}

	public IEnumerable<VehicleDefinition> Offered
		=> VehicleCatalog.Config.Vehicles.Where( x => VehicleIds.Count == 0 || VehicleIds.Contains( x.Id ) );

	public static Garage Find( Guid id ) => Game.ActiveScene?.Directory.FindByGuid( id )?.GetComponent<Garage>();

	public static int ActiveCount( string vehicleId ) => Vehicle.All.Count( x => !x.IsWrecked && x.VehicleId == vehicleId );

	/// <summary>
	/// The vehicle this player has taken out, or null.
	/// </summary>
	public static Vehicle OwnedBy( Soldier soldier )
		=> soldier.IsValid() ? Vehicle.All.FirstOrDefault( x => !x.IsWrecked && x.OwnerNumber == soldier.CharacterNumber ) : null;

	/// <summary>
	/// Host: the owner of a destroyed vehicle waits before he may take another one.
	/// </summary>
	public static void StartCooldown( int ownerNumber, VehicleDefinition def )
	{
		if ( ownerNumber == 0 || def is null || def.Cooldown <= 0 ) return;
		_cooldowns[$"{ownerNumber}:{def.Id}"] = def.Cooldown;
	}

	// ---------- IPressable ----------

	bool IPressable.CanPress( IPressable.Event e )
	{
		var soldier = e.Source?.GetComponent<Soldier>();
		return soldier.IsValid() && !soldier.IsRestrained
			&& soldier.GetComponent<SoldierHealth>() is not { IsDead: true }
			&& !VehicleSeat.Of( soldier ).IsValid();
	}

	bool IPressable.Press( IPressable.Event e )
	{
		if ( GameMenus.GarageId == GameObject.Id )
			GameMenus.CloseGarage();
		else
			GameMenus.OpenGarage( GameObject.Id );

		return true;
	}

	IPressable.Tooltip? IPressable.GetTooltip( IPressable.Event e )
		=> new IPressable.Tooltip( Title, "garage", "Открыть гараж" );

	// ---------- requests from the menu ----------

	[Rpc.Host]
	public static void RequestSpawn( Guid garageId, string vehicleId )
	{
		Find( garageId )?.SpawnFor( Rpc.Caller, vehicleId );
	}

	/// <summary>
	/// Puts the caller's own vehicle away.
	/// </summary>
	[Rpc.Host]
	public static void RequestReturn( Guid garageId )
	{
		Find( garageId )?.Return( Rpc.Caller );
	}

	/// <summary>
	/// Repairs, refuels and rearms every vehicle standing at the garage.
	/// </summary>
	[Rpc.Host]
	public static void RequestService( Guid garageId )
	{
		Find( garageId )?.Service( Rpc.Caller );
	}

	// ---------- host ----------

	Soldier Validate( Connection caller )
	{
		var soldier = Soldier.FindByConnection( caller );
		if ( !soldier.IsValid() || soldier.IsRestrained ) return null;
		if ( soldier.GetComponent<SoldierHealth>() is { IsDead: true } ) return null;

		if ( soldier.WorldPosition.Distance( WorldPosition ) > MaxUseDistance + 50f )
		{
			Notify.Send( caller, "Вы слишком далеко от гаража" );
			return null;
		}

		if ( _lastAction.TryGetValue( caller.Id, out var since ) && since < ActionCooldown ) return null;
		_lastAction[caller.Id] = 0;

		return soldier;
	}

	void SpawnFor( Connection caller, string vehicleId )
	{
		var soldier = Validate( caller );
		if ( soldier is null ) return;

		var def = Offered.FirstOrDefault( x => x.Id == vehicleId );
		var error = VehicleCatalog.CheckAccess( soldier, def ) ?? CheckLimits( soldier, def );
		if ( error is not null )
		{
			Notify.Send( caller, error );
			return;
		}

		if ( FindSpawn( def ) is not { } place )
		{
			Notify.Send( caller, "Площадка занята — освободите место" );
			return;
		}

		if ( BaseSupplies.InUse && BaseSupplies.Instance.Fuel < def.Fuel * SupplyCatalog.Config.MinFuelShare )
		{
			Notify.Send( caller, "На складе базы нет топлива — нужен подвоз с тылового склада" );
			return;
		}

		var vehicle = Vehicle.Spawn( def, place, soldier );
		if ( !vehicle.IsValid() )
		{
			Notify.Send( caller, "Не удалось выдать технику" );
			return;
		}

		vehicle.EmptyTanks();
		var full = vehicle.Restock();

		Notify.Send( caller, $"{def.Name}: стоит на площадке у гаража" );
		if ( !full ) Notify.Send( caller, "На складе не хватило топлива или боеприпасов: выдано, сколько было" );
		Log.Info( $"[MilitaryRP] {soldier} взял технику: {def.Name}" );
	}

	static string CheckLimits( Soldier soldier, VehicleDefinition def )
	{
		var config = VehicleCatalog.Config;
		var active = Vehicle.All.Where( x => !x.IsWrecked ).ToList();

		if ( config.MaxPerPlayer > 0 && active.Count( x => x.OwnerNumber == soldier.CharacterNumber ) >= config.MaxPerPlayer )
			return "Вы уже взяли технику — сначала верните её";

		if ( active.Count >= config.MaxActive ) return "На карте слишком много техники";
		if ( active.Count( x => x.VehicleId == def.Id ) >= def.MaxActive ) return $"{def.Name}: вся техника уже выдана";

		if ( _cooldowns.TryGetValue( $"{soldier.CharacterNumber}:{def.Id}", out var until ) && until > 0 )
			return $"{def.Name}: новая через {MathF.Ceiling( (float)until.Relative ):0} с";

		return null;
	}

	/// <summary>
	/// The first spawn place with nothing on it.
	/// </summary>
	Transform? FindSpawn( VehicleDefinition def )
	{
		var rotation = Rotation.FromYaw( WorldRotation.Yaw() + SpawnYaw );
		var half = def.Footprint > 0 ? def.Footprint : def.WheelX.Max( x => MathF.Abs( x ) ) + 50f;
		var box = new BBox( new Vector3( -half, -half, 0 ), new Vector3( half, half, 80 ) );

		foreach ( var point in SpawnPoints )
		{
			var position = WorldPosition + WorldRotation * point;

			// Onto the ground, if there is any near.
			var ground = Scene.Trace.Ray( position + Vector3.Up * 100f, position + Vector3.Down * 200f )
				.WithoutTags( "trigger", "playerclip", "player", GameManager.PlayerColliderTag )
				.Run();
			if ( ground.Hit ) position = ground.EndPosition;

			var blocked = Scene.Trace.Box( box, position + Vector3.Up * 20f, position + Vector3.Up * 21f )
				.WithoutTags( "trigger", "playerclip" )
				.Run();
			if ( blocked.Hit || blocked.StartedSolid ) continue;

			return new Transform( position + Vector3.Up * 6f, rotation );
		}

		return null;
	}

	void Return( Connection caller )
	{
		var soldier = Validate( caller );
		if ( soldier is null ) return;

		var vehicle = OwnedBy( soldier );
		if ( !vehicle.IsValid() )
		{
			Notify.Send( caller, "Вы не брали технику" );
			return;
		}

		if ( vehicle.WorldPosition.Distance( WorldPosition ) > ServiceRadius )
		{
			Notify.Send( caller, "Подгоните технику к гаражу" );
			return;
		}

		if ( !vehicle.IsEmpty )
		{
			Notify.Send( caller, "В технике люди" );
			return;
		}

		Notify.Send( caller, $"{vehicle.Title}: возвращено в гараж" );
		Log.Info( $"[MilitaryRP] {soldier} вернул технику: {vehicle.Title}" );
		vehicle.GiveBack();
		vehicle.Remove();
	}

	void Service( Connection caller )
	{
		var soldier = Validate( caller );
		if ( soldier is null ) return;

		var names = new List<string>();
		var full = true;
		foreach ( var vehicle in Vehicle.All.ToArray() )
		{
			if ( vehicle.IsWrecked || vehicle.WorldPosition.Distance( WorldPosition ) > ServiceRadius ) continue;
			vehicle.Repair();
			full &= vehicle.Restock();
			names.Add( vehicle.Title );
		}

		Notify.Send( caller, names.Count == 0
			? "У гаража нет техники"
			: $"Отремонтировано, заправлено и снаряжено: {string.Join( ", ", names )}" );

		if ( !full ) Notify.Send( caller, "На складе не хватило топлива или боеприпасов: выдано, сколько было" );
	}
}
