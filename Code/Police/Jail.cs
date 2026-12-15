namespace MilitaryRP;

/// <summary>
/// Detention cell (изолятор). Arrested soldiers are put inside and brought back if they get out.
/// The GameObject's position is the middle of the floor; <see cref="Size"/> is the inside of the cell.
/// With <see cref="BuildWalls"/> four walls are built around it when the scene starts (on every machine),
/// so a test map needs nothing else. On a real map, model the cell and turn walls off.
/// </summary>
[Title( "Jail" ), Category( "Military RP" ), Icon( "lock" )]
public sealed class Jail : Component
{
	/// <summary>
	/// Inside size: length, width, wall height.
	/// </summary>
	[Property] public Vector3 Size { get; set; } = new( 200, 200, 128 );

	[Property] public bool BuildWalls { get; set; } = true;

	[Property] public float WallThickness { get; set; } = 8;

	[Property] public Color WallColor { get; set; } = new( 0.42f, 0.44f, 0.4f );

	public static Jail Find() => Game.ActiveScene?.GetAllComponents<Jail>().FirstOrDefault();

	protected override void OnStart()
	{
		if ( BuildWalls ) CreateWalls();
	}

	/// <summary>
	/// Is this world position inside the cell (with a little slack)?
	/// </summary>
	public bool Contains( Vector3 position )
	{
		var local = WorldTransform.PointToLocal( position );
		return MathF.Abs( local.x ) <= Size.x / 2 + 24
			&& MathF.Abs( local.y ) <= Size.y / 2 + 24
			&& local.z >= -64 && local.z <= Size.z + 64;
	}

	/// <summary>
	/// A spot inside, away from the walls.
	/// </summary>
	public Transform RandomPoint()
	{
		var x = ((float)Random.Shared.NextDouble() - 0.5f) * Size.x * 0.5f;
		var y = ((float)Random.Shared.NextDouble() - 0.5f) * Size.y * 0.5f;
		return new Transform( WorldTransform.PointToWorld( new Vector3( x, y, 8 ) ), WorldRotation );
	}

	void CreateWalls()
	{
		var model = Model.Load( "models/dev/box.vmdl" );
		if ( model is null || model.IsError ) return;

		var half = Size / 2;
		var t = WallThickness;
		var h = Size.z;

		Wall( model, new Vector3( half.x + t / 2, 0, h / 2 ), new Vector3( t, Size.y + t * 2, h ) );
		Wall( model, new Vector3( -half.x - t / 2, 0, h / 2 ), new Vector3( t, Size.y + t * 2, h ) );
		Wall( model, new Vector3( 0, half.y + t / 2, h / 2 ), new Vector3( Size.x, t, h ) );
		Wall( model, new Vector3( 0, -half.y - t / 2, h / 2 ), new Vector3( Size.x, t, h ) );
	}

	/// <summary>
	/// A box of <paramref name="size"/> units centred on <paramref name="center"/> (local), whatever the size of the box model.
	/// </summary>
	void Wall( Model model, Vector3 center, Vector3 size )
	{
		var bounds = model.Bounds;
		var scale = new Vector3( size.x / bounds.Size.x, size.y / bounds.Size.y, size.z / bounds.Size.z );

		var go = new GameObject( GameObject, false, "Jail Wall" );
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		go.LocalScale = scale;
		go.LocalPosition = center - new Vector3( bounds.Center.x * scale.x, bounds.Center.y * scale.y, bounds.Center.z * scale.z );

		var renderer = go.AddComponent<ModelRenderer>();
		renderer.Model = model;
		renderer.Tint = WallColor;

		var collider = go.AddComponent<BoxCollider>();
		collider.Center = bounds.Center;
		collider.Scale = bounds.Size;
		collider.Static = true;

		go.Enabled = true;
	}
}
