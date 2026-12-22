namespace MilitaryRP;

/// <summary>
/// Root of config/uniforms.json: what each unit wears.
/// </summary>
public sealed class UniformConfig
{
	/// <summary>
	/// Checked from top to bottom, the first one that fits the soldier is worn.
	/// </summary>
	public List<UniformDefinition> Uniforms { get; set; } = new();

	/// <summary>
	/// Officers of <see cref="OfficerHatUnits"/> wear this instead of their unit's hat or helmet. Empty = off.
	/// </summary>
	public string OfficerHat { get; set; }
	public List<string> OfficerHatUnits { get; set; } = new();
}

public sealed class UniformDefinition
{
	public string Name { get; set; }

	/// <summary>
	/// Empty = every unit / service / rank.
	/// </summary>
	public List<string> Units { get; set; } = new();
	public List<string> Services { get; set; } = new();
	public string MinRank { get; set; }

	/// <summary>
	/// Paths of .clothing resources.
	/// </summary>
	public List<string> Items { get; set; } = new();

	public bool Fits( Soldier soldier )
	{
		if ( Units is { Count: > 0 } && !Units.Contains( soldier.UnitId ) ) return false;
		if ( Services is { Count: > 0 } && !Services.Contains( soldier.ServiceId ) ) return false;
		if ( string.IsNullOrEmpty( MinRank ) ) return true;

		var need = UnitCatalog.GetRankIndex( soldier.Unit, MinRank );
		return need >= 0 && soldier.RankIndex >= need;
	}
}

public static class UniformCatalog
{
	public const string ConfigPath = "config/uniforms.json";

	static UniformConfig _config;

	public static UniformConfig Config
	{
		get
		{
			if ( _config is null ) Load();
			return _config;
		}
	}

	public static void Load()
	{
		UniformConfig config = null;

		try
		{
			if ( FileSystem.Mounted.FileExists( ConfigPath ) )
				config = FileSystem.Mounted.ReadJson<UniformConfig>( ConfigPath );
		}
		catch ( Exception e )
		{
			Log.Error( $"[MilitaryRP] {ConfigPath} is not valid JSON: {e.Message}" );
		}

		if ( config is null ) Log.Error( $"[MilitaryRP] Could not read {ConfigPath}, soldiers will have no uniform." );

		config ??= new UniformConfig();
		config.Uniforms ??= new();
		config.OfficerHatUnits ??= new();
		config.Uniforms.RemoveAll( x => x?.Items is null );
		_config = config;
	}

	public static UniformDefinition For( Soldier soldier ) => Config.Uniforms.FirstOrDefault( x => x.Fits( soldier ) );
}

/// <summary>
/// Dresses the soldier's body for his unit, service and rank. Runs on every client by itself from the
/// synced identity, so nothing extra goes over the network.
/// </summary>
[Title( "Uniform" ), Category( "Military RP" ), Icon( "checkroom" )]
public sealed class Uniform : Component
{
	string _worn;

	protected override void OnUpdate()
	{
		if ( Application.IsDedicatedServer ) return;

		var soldier = GetComponent<Soldier>();
		if ( !soldier.IsValid() || string.IsNullOrEmpty( soldier.UnitId ) ) return;

		var key = $"{soldier.UnitId}|{soldier.ServiceId}|{soldier.RankId}";
		if ( key == _worn ) return;

		// A dead soldier's body is switched off: he changes when he gets up.
		var body = GetComponent<PlayerController>()?.Renderer;
		if ( !body.IsValid() || !body.Active ) return;

		_worn = key;
		Dress( soldier, body );
	}

	static void Dress( Soldier soldier, SkinnedModelRenderer body )
	{
		var outfit = new ClothingContainer { PrefersHuman = true };
		var config = UniformCatalog.Config;
		var officerHat = soldier.IsOfficer && config.OfficerHatUnits.Contains( soldier.UnitId )
			? Find( config.OfficerHat )
			: null;

		foreach ( var path in UniformCatalog.For( soldier )?.Items ?? new() )
		{
			var item = Find( path );
			if ( item is null ) continue;
			if ( officerHat is not null && !item.CanBeWornWith( officerHat ) ) continue;

			Wear( outfit, item );
		}

		if ( officerHat is not null ) Wear( outfit, officerHat );

		// Faces differ a little: age and skin tone come from the service number, the same on every client.
		outfit.Tint = soldier.CharacterNumber * 0.618034f % 1f;
		outfit.Age = soldier.CharacterNumber * 0.414214f % 1f * 0.6f;

		var dresser = Dresser.GetOrCreate( body );
		dresser.UpdateAppearance( outfit );
		dresser.Apply( outfit );
	}

	/// <summary>
	/// Straight into the list: ClothingContainer.Add throws out the shirt when a vest is put over it,
	/// because both claim the arms. Together they look right.
	/// </summary>
	static void Wear( ClothingContainer outfit, Clothing item )
		=> outfit.Clothing.Add( new ClothingContainer.ClothingEntry( item ) );

	static Clothing Find( string path )
	{
		if ( string.IsNullOrWhiteSpace( path ) ) return null;

		var item = ResourceLibrary.Get<Clothing>( path );
		if ( item is null ) Log.Warning( $"[MilitaryRP] Clothing '{path}' from {UniformCatalog.ConfigPath} not found" );
		return item;
	}
}
