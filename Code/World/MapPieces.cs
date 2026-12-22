namespace MilitaryRP;

/// <summary>
/// A box or a slope: walls, floors, roads, cover. Its bottom centre is the GameObject's position.
/// </summary>
[Title( "Map Block" ), Category( "Military RP Map" ), Icon( "crop_square" )]
public sealed class MapBlock : MapPiece
{
	[Property] public Vector3 Size { get; set; } = new( 100, 100, 100 );
	[Property] public Material Material { get; set; }
	[Property] public float TextureSize { get; set; } = 128;

	/// <summary>
	/// A slope rising along +X instead of a box.
	/// </summary>
	[Property] public bool Ramp { get; set; }

	protected override int Signature() => HashCode.Combine( Size, Material, TextureSize, Ramp, Collide, Tint );

	protected override Model BuildModel()
	{
		var mesh = new MapMesh { TextureSize = TextureSize };
		var mins = new Vector3( -Size.x / 2, -Size.y / 2, 0 );
		var maxs = new Vector3( Size.x / 2, Size.y / 2, Size.z );

		if ( Ramp ) mesh.Ramp( mins, maxs, Material );
		else mesh.Box( mins, maxs, Material );

		return mesh.Create();
	}
}

/// <summary>
/// A house with doors, windows, stairs and a flat roof.
///
/// Each wall is described by a string, one letter per equal part of the wall, seen from above going along +X or +Y:
/// d — door, w — window, g — wide gate, any other letter — solid wall. "wdw" is a door between two windows.
/// Doors and gates become windows on the upper floors.
/// </summary>
[Title( "Map House" ), Category( "Military RP Map" ), Icon( "home" )]
public sealed class MapHouse : MapPiece
{
	/// <summary>
	/// Outside length (X) and width (Y).
	/// </summary>
	[Property] public Vector2 Size { get; set; } = new( 400, 320 );
	[Property] public int Storeys { get; set; } = 1;
	[Property] public float StoreyHeight { get; set; } = 136;
	[Property] public float WallThickness { get; set; } = 10;

	/// <summary>
	/// The wall facing +X, −X, +Y and −Y.
	/// </summary>
	[Property] public string Front { get; set; } = "wdw";
	[Property] public string Back { get; set; } = "ww";
	[Property] public string Left { get; set; } = "w";
	[Property] public string Right { get; set; } = "w";

	[Property] public bool Roof { get; set; } = true;
	[Property] public float Parapet { get; set; } = 20;

	[Property] public Material WallMaterial { get; set; }
	[Property] public Material FloorMaterial { get; set; }
	[Property] public Material RoofMaterial { get; set; }

	const float Slab = 8;
	const float FloorTop = 2;
	const float StairWidth = 60;
	const float StairStep = 8;
	const float StairRun = 11;

	protected override int Signature() => HashCode.Combine(
		HashCode.Combine( Size, Storeys, StoreyHeight, WallThickness, Roof, Parapet ),
		HashCode.Combine( Front, Back, Left, Right ),
		HashCode.Combine( WallMaterial, FloorMaterial, RoofMaterial, Collide, Tint ) );

	protected override Model BuildModel()
	{
		var mesh = new MapMesh();
		var x = Size.x / 2;
		var y = Size.y / 2;
		var t = WallThickness;
		var storeys = Math.Clamp( Storeys, 1, 6 );

		// The foundation goes into the ground, so a slightly uneven spot doesn't leave a gap.
		mesh.Box( new Vector3( -x, -y, -30 ), new Vector3( x, y, FloorTop ), FloorMaterial );

		for ( var i = 0; i < storeys; i++ )
		{
			var z = i * StoreyHeight + (i == 0 ? FloorTop : 0);
			var top = (i + 1) * StoreyHeight;

			Wall( mesh, false, x - t, x, -y, y, z, top, Openings( Front, i ) );
			Wall( mesh, false, -x, -x + t, -y, y, z, top, Openings( Back, i ) );
			Wall( mesh, true, y - t, y, -x + t, x - t, z, top, Openings( Left, i ) );
			Wall( mesh, true, -y, -y + t, -x + t, x - t, z, top, Openings( Right, i ) );

			if ( i > 0 ) UpperFloor( mesh, i, x, y, t );
		}

		if ( !Roof ) return mesh.Create();

		var roof = storeys * StoreyHeight;
		// Wider and lower than the walls, or sunlight leaks through the joint.
		mesh.Box( new Vector3( -x - 8f, -y - 8f, roof - 4f ), new Vector3( x + 8f, y + 8f, roof + Slab ), RoofMaterial );

		if ( Parapet > 0 )
		{
			var a = roof + Slab;
			var b = a + Parapet;
			mesh.Box( new Vector3( x - t, -y, a ), new Vector3( x, y, b ), WallMaterial );
			mesh.Box( new Vector3( -x, -y, a ), new Vector3( -x + t, y, b ), WallMaterial );
			mesh.Box( new Vector3( -x + t, y - t, a ), new Vector3( x - t, y, b ), WallMaterial );
			mesh.Box( new Vector3( -x + t, -y, a ), new Vector3( x - t, -y + t, b ), WallMaterial );
		}

		return mesh.Create();
	}

	static string Openings( string wall, int storey )
	{
		wall = string.IsNullOrEmpty( wall ) ? "-" : wall.ToLowerInvariant();
		return storey == 0 ? wall : wall.Replace( 'd', 'w' ).Replace( 'g', 'w' );
	}

	/// <summary>
	/// The floor of an upper storey with a stairwell along the back wall, and the stairs leading up to it.
	/// </summary>
	void UpperFloor( MapMesh mesh, int storey, float x, float y, float t )
	{
		var z = storey * StoreyHeight;
		var from = (storey - 1) * StoreyHeight + (storey == 1 ? FloorTop : 0);

		// Every other flight starts from the opposite side, so they don't run into each other.
		var flip = storey % 2 == 0 ? -1f : 1f;
		var steps = (int)MathF.Ceiling( (z - from) / StairStep );
		var rise = (z - from) / steps;
		var left = -x + t;
		var right = left + StairWidth;
		var start = -y + t + 50f;
		var end = start + steps * StairRun;

		for ( var i = 0; i < steps; i++ )
		{
			var a = (start + i * StairRun) * flip;
			var b = (start + (i + 1) * StairRun) * flip;
			var top = from + (i + 1) * rise;
			mesh.Box( new Vector3( left, Math.Min( a, b ), Math.Max( from, top - 24f ) ), new Vector3( right, Math.Max( a, b ), top ), FloorMaterial );
		}

		var hole0 = (start + 30f) * flip;
		var hole1 = end * flip;
		var low = Math.Min( hole0, hole1 );
		var high = Math.Max( hole0, hole1 );

		mesh.Box( new Vector3( right, -y + t, z - Slab ), new Vector3( x - t, y - t, z ), FloorMaterial );
		mesh.Box( new Vector3( left, -y + t, z - Slab ), new Vector3( right, low, z ), FloorMaterial );
		mesh.Box( new Vector3( left, high, z - Slab ), new Vector3( right, y - t, z ), FloorMaterial );
	}

	/// <summary>
	/// One wall with its openings. <paramref name="alongX"/>: runs along X, otherwise along Y;
	/// near/far are its two faces, from/to its ends.
	/// </summary>
	void Wall( MapMesh mesh, bool alongX, float near, float far, float from, float to, float bottom, float top, string openings )
	{
		var part = (to - from) / openings.Length;
		var cursor = from;

		for ( var i = 0; i < openings.Length; i++ )
		{
			var (width, low, high) = openings[i] switch
			{
				'd' => (64f, 0f, 104f),
				'g' => (200f, 0f, 124f),
				'w' => (60f, 42f, 96f),
				_ => (0f, 0f, 0f)
			};
			if ( width <= 0 ) continue;

			width = Math.Min( width, part - 8f );
			var middle = from + part * (i + 0.5f);
			var a = middle - width / 2;
			var b = middle + width / 2;

			Piece( cursor, a, bottom, top );
			if ( low > 0 ) Piece( a, b, bottom, bottom + low );
			Piece( a, b, Math.Min( bottom + high, top ), top );
			cursor = b;
		}

		Piece( cursor, to, bottom, top );

		void Piece( float a, float b, float z0, float z1 )
		{
			if ( alongX ) mesh.Box( new Vector3( a, near, z0 ), new Vector3( b, far, z1 ), WallMaterial );
			else mesh.Box( new Vector3( near, a, z0 ), new Vector3( far, b, z1 ), WallMaterial );
		}
	}
}

/// <summary>
/// The ground: gentle hills made from a seed, flat where the base, the roads and the village stand,
/// with high hills around the edge that keep everyone on the map.
/// </summary>
[Title( "Map Terrain" ), Category( "Military RP Map" ), Icon( "landscape" )]
public sealed class MapTerrain : MapPiece
{
	[Property] public float Size { get; set; } = 28000;
	[Property] public float Cell { get; set; } = 200;
	[Property] public int Seed { get; set; } = 7;

	/// <summary>
	/// Height of the ordinary hills and of the ridge around the map.
	/// </summary>
	[Property] public float Hills { get; set; } = 320;
	[Property] public float EdgeHeight { get; set; } = 2600;
	[Property] public float EdgeWidth { get; set; } = 4500;

	/// <summary>
	/// Flat places in world coordinates: centre X, centre Y, half length, half width.
	/// </summary>
	[Property] public List<Vector4> Flat { get; set; } = new();

	/// <summary>
	/// Distance from a flat place to full-size hills.
	/// </summary>
	[Property] public float Blend { get; set; } = 1400;

	[Property] public Material Material { get; set; }
	[Property] public float TextureSize { get; set; } = 256;

	protected override int Signature()
	{
		var hash = HashCode.Combine( Size, Cell, Seed, Hills, EdgeHeight, EdgeWidth, Blend, Material );
		foreach ( var flat in Flat ?? new() ) hash = HashCode.Combine( hash, flat );
		return HashCode.Combine( hash, TextureSize, Tint, Collide );
	}

	protected override Model BuildModel()
	{
		var origin = WorldPosition;
		return MapMesh.Ground( Size, Cell, TextureSize, Material, ( x, y ) => HeightAt( x + origin.x, y + origin.y, origin ) );
	}

	/// <summary>
	/// Ground height at a world position, relative to the terrain object.
	/// </summary>
	public float HeightAt( Vector3 world ) => HeightAt( world.x, world.y, WorldPosition );

	float HeightAt( float x, float y, Vector3 origin )
	{
		var distance = float.MaxValue;
		foreach ( var flat in Flat ?? new() )
		{
			var dx = Math.Max( MathF.Abs( x - flat.x ) - flat.z, 0f );
			var dy = Math.Max( MathF.Abs( y - flat.y ) - flat.w, 0f );
			distance = Math.Min( distance, MathF.Sqrt( dx * dx + dy * dy ) );
		}

		var open = Smooth( distance / Math.Max( Blend, 1f ) );
		var hills = (Noise( x / 1900f, y / 1900f ) * 0.7f + Noise( x / 700f + 31f, y / 700f + 17f ) * 0.3f) * Hills * open;

		var edge = Size / 2f - Math.Max( MathF.Abs( x - origin.x ), MathF.Abs( y - origin.y ) );
		var ridge = Smooth( 1f - edge / Math.Max( EdgeWidth, 1f ) );
		return hills + ridge * EdgeHeight * (0.7f + 0.6f * Noise( x / 1300f + 5f, y / 1300f + 9f ));
	}

	static float Smooth( float t )
	{
		t = Math.Clamp( t, 0f, 1f );
		return t * t * (3f - 2f * t);
	}

	/// <summary>
	/// Smooth noise 0..1, the same on every machine.
	/// </summary>
	float Noise( float x, float y )
	{
		var x0 = (int)MathF.Floor( x );
		var y0 = (int)MathF.Floor( y );
		var fx = Smooth( x - x0 );
		var fy = Smooth( y - y0 );

		var a = MathX.Lerp( Hash( x0, y0 ), Hash( x0 + 1, y0 ), fx );
		var b = MathX.Lerp( Hash( x0, y0 + 1 ), Hash( x0 + 1, y0 + 1 ), fx );
		return MathX.Lerp( a, b, fy );
	}

	float Hash( int x, int y )
	{
		unchecked
		{
			var h = (uint)(x * 374761393 + y * 668265263 + Seed * 974634777);
			h = (h ^ (h >> 13)) * 1274126177;
			return ((h ^ (h >> 16)) & 0xFFFF) / 65535f;
		}
	}
}
