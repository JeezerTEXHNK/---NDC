namespace MilitaryRP;

/// <summary>
/// Collects boxes and triangles, then turns them into one model with collision.
/// Textures are laid out in world units, so walls of any size keep the same brick size.
/// </summary>
public sealed class MapMesh
{
	sealed class Part
	{
		public readonly List<SimpleVertex> Vertices = new();
		public readonly List<int> Indices = new();
		public BBox Bounds;
	}

	readonly Dictionary<Material, Part> _parts = new();
	readonly List<BBox> _boxes = new();
	readonly List<List<Vector3>> _hulls = new();

	public float TextureSize { get; set; } = 128;

	Part For( Material material )
	{
		material ??= Material.Load( "materials/dev/dev_nonmetal_rough80.vmat" );
		if ( _parts.TryGetValue( material, out var part ) ) return part;
		return _parts[material] = new Part();
	}

	/// <summary>
	/// A box between two corners.
	/// </summary>
	public void Box( Vector3 mins, Vector3 maxs, Material material, bool collide = true )
	{
		if ( maxs.x - mins.x < 0.1f || maxs.y - mins.y < 0.1f || maxs.z - mins.z < 0.1f ) return;

		var corners = new Vector3[8];
		for ( var i = 0; i < 8; i++ )
			corners[i] = new Vector3( (i & 1) == 0 ? mins.x : maxs.x, (i & 2) == 0 ? mins.y : maxs.y, (i & 4) == 0 ? mins.z : maxs.z );

		Solid( corners, material );
		if ( collide ) _boxes.Add( new BBox( mins, maxs ) );
	}

	/// <summary>
	/// A slope rising along +X from the ground to the full height.
	/// </summary>
	public void Ramp( Vector3 mins, Vector3 maxs, Material material, bool collide = true )
	{
		var corners = new Vector3[8];
		for ( var i = 0; i < 8; i++ )
		{
			var far = (i & 1) != 0;
			corners[i] = new Vector3( far ? maxs.x : mins.x, (i & 2) == 0 ? mins.y : maxs.y, (i & 4) != 0 && far ? maxs.z : mins.z );
		}

		Solid( corners, material );
		if ( collide ) _hulls.Add( corners.Distinct().ToList() );
	}

	void Solid( Vector3[] c, Material material )
	{
		Quad( c[4], c[5], c[7], c[6], material ); // top
		Quad( c[0], c[2], c[3], c[1], material ); // bottom
		Quad( c[1], c[3], c[7], c[5], material ); // +x
		Quad( c[0], c[4], c[6], c[2], material ); // -x
		Quad( c[2], c[6], c[7], c[3], material ); // +y
		Quad( c[0], c[1], c[5], c[4], material ); // -y
	}

	/// <summary>
	/// Corners counter-clockwise when looked at from outside.
	/// </summary>
	void Quad( Vector3 a, Vector3 b, Vector3 c, Vector3 d, Material material )
	{
		var normal = Vector3.Cross( c - a, d - b );
		if ( normal.LengthSquared < 0.0001f ) return;
		normal = normal.Normal;

		var part = For( material );
		var start = part.Vertices.Count;
		Add( part, a, normal );
		Add( part, b, normal );
		Add( part, c, normal );
		Add( part, d, normal );
		part.Indices.AddRange( new[] { start, start + 1, start + 2, start, start + 2, start + 3 } );
	}

	void Add( Part part, Vector3 position, Vector3 normal )
	{
		var (tangent, uv) = Project( position, normal );
		if ( part.Vertices.Count == 0 ) part.Bounds = new BBox( position, position );
		part.Bounds = part.Bounds.AddPoint( position );
		part.Vertices.Add( new SimpleVertex( position, normal, tangent, uv ) );
	}

	(Vector3 Tangent, Vector2 Uv) Project( Vector3 p, Vector3 normal )
	{
		var size = Math.Max( TextureSize, 1f );
		if ( MathF.Abs( normal.z ) > 0.6f ) return (Vector3.Forward, new Vector2( p.x, -p.y ) / size);
		if ( MathF.Abs( normal.x ) > MathF.Abs( normal.y ) ) return (Vector3.Left, new Vector2( p.y, -p.z ) / size);
		return (Vector3.Forward, new Vector2( p.x, -p.z ) / size);
	}

	/// <summary>
	/// A grid of heights (ground). <paramref name="height"/> gives z for local x, y.
	/// </summary>
	public static Model Ground( float size, float cell, float textureSize, Material material, Func<float, float, float> height )
	{
		var count = Math.Clamp( (int)MathF.Ceiling( size / Math.Max( cell, 50f ) ), 1, 250 );
		var step = size / count;
		var half = size / 2f;

		var vertices = new List<SimpleVertex>( (count + 1) * (count + 1) );
		var positions = new List<Vector3>( vertices.Capacity );
		var indices = new List<int>( count * count * 6 );
		var bounds = new BBox( Vector3.Zero, Vector3.Zero );

		for ( var iy = 0; iy <= count; iy++ )
		{
			for ( var ix = 0; ix <= count; ix++ )
			{
				var x = ix * step - half;
				var y = iy * step - half;
				var position = new Vector3( x, y, height( x, y ) );
				var normal = new Vector3( height( x - 20f, y ) - height( x + 20f, y ), height( x, y - 20f ) - height( x, y + 20f ), 40f ).Normal;

				positions.Add( position );
				bounds = bounds.AddPoint( position );
				vertices.Add( new SimpleVertex( position, normal, Vector3.Forward, new Vector2( x, -y ) / textureSize ) );
			}
		}

		for ( var iy = 0; iy < count; iy++ )
		{
			for ( var ix = 0; ix < count; ix++ )
			{
				var a = iy * (count + 1) + ix;
				var b = a + 1;
				var c = a + count + 2;
				var d = a + count + 1;
				indices.AddRange( new[] { a, b, c, a, c, d } );
			}
		}

		var builder = Model.Builder.AddCollisionMesh( positions, indices );
		if ( !Application.IsDedicatedServer ) builder.AddMesh( Build( material, vertices, indices, bounds ) );
		return builder.Create();
	}

	static Mesh Build( Material material, List<SimpleVertex> vertices, List<int> indices, BBox bounds )
	{
		var mesh = new Mesh( material );
		mesh.CreateVertexBuffer( vertices.Count, vertices );
		mesh.CreateIndexBuffer( indices.Count, indices );
		mesh.Bounds = bounds;
		return mesh;
	}

	public Model Create()
	{
		var builder = Model.Builder;

		if ( !Application.IsDedicatedServer )
		{
			foreach ( var (material, part) in _parts )
				builder.AddMesh( Build( material, part.Vertices, part.Indices, part.Bounds ) );
		}

		foreach ( var box in _boxes )
			builder.AddCollisionBox( box.Size * 0.5f, box.Center );

		foreach ( var hull in _hulls )
			builder.AddCollisionHull( hull );

		return builder.Create();
	}
}

/// <summary>
/// A piece of the map whose model is made in code from a few numbers, in the editor and in the game alike.
/// Only the numbers are saved in the scene and every machine builds the same model from them.
/// </summary>
public abstract class MapPiece : Component, Component.ExecuteInEditor
{
	const ComponentFlags Generated = ComponentFlags.NotSaved | ComponentFlags.NotNetworked | ComponentFlags.NotCloned | ComponentFlags.Hidden;

	[Property] public Color Tint { get; set; } = Color.White;
	[Property] public bool Collide { get; set; } = true;

	ModelRenderer _renderer;
	ModelCollider _collider;
	int _built;

	protected abstract Model BuildModel();

	/// <summary>
	/// Changes when the piece has to be rebuilt.
	/// </summary>
	protected abstract int Signature();

	protected override void OnEnabled() => Rebuild();

	protected override void OnDisabled()
	{
		_renderer?.Destroy();
		_collider?.Destroy();
		_renderer = null;
		_collider = null;
		_built = 0;
	}

	protected override void OnUpdate()
	{
		// In the editor the numbers may be changed by hand at any time.
		if ( Scene.IsEditor && Signature() != _built ) Rebuild();
	}

	void Rebuild()
	{
		_built = Signature();
		var model = BuildModel();
		if ( model is null ) return;

		if ( !Application.IsDedicatedServer )
		{
			if ( !_renderer.IsValid() )
			{
				_renderer = AddComponent<ModelRenderer>( false );
				_renderer.Flags |= Generated;
			}

			_renderer.Model = model;
			_renderer.Tint = Tint;
			_renderer.Enabled = true;
		}

		if ( !Collide )
		{
			_collider?.Destroy();
			_collider = null;
			return;
		}

		if ( !_collider.IsValid() )
		{
			_collider = AddComponent<ModelCollider>( false );
			_collider.Flags |= Generated;
			_collider.Static = true;
		}

		_collider.Model = model;
		_collider.Enabled = true;
	}
}
