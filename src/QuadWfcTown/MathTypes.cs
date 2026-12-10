using System;

namespace QuadWfcTown;

/// <summary>
/// Dependency-free 2D integer vector (matches Unity.Mathematics int2 / axial hex coords).
/// </summary>
public readonly record struct Int2(int X, int Y)
{
    public static Int2 operator +(Int2 a, Int2 b) => new(a.X + b.X, a.Y + b.Y);
    public static Int2 operator -(Int2 a, Int2 b) => new(a.X - b.X, a.Y - b.Y);
    public static Int2 operator *(Int2 a, int s) => new(a.X * s, a.Y * s);
}

/// <summary>
/// Dependency-free 3D integer vector (used for cube hex coords q + r + s = 0).
/// </summary>
public readonly record struct Int3(int X, int Y, int Z)
{
    public static Int3 operator +(Int3 a, Int3 b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
    public static Int3 operator -(Int3 a, Int3 b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
    public static Int3 operator *(Int3 a, int s) => new(a.X * s, a.Y * s, a.Z * s);
}

/// <summary>
/// 2D floating-point vector used on the horizontal XZ ground plane.
/// </summary>
public readonly record struct Vec2(float X, float Y)
{
    public static readonly Vec2 Zero = new(0f, 0f);

    public float LengthSq => X * X + Y * Y;
    public float Length => MathF.Sqrt(LengthSq);

    public Vec2 Normalized()
    {
        float len = Length;
        return len > 1e-8f ? new Vec2(X / len, Y / len) : Zero;
    }

    /// <summary>Rotates 90 degrees counter-clockwise in XZ: (x, y) -> (-y, x).</summary>
    public Vec2 Rotate90() => new(-Y, X);

    /// <summary>Rotates 180 degrees: (x, y) -> (-x, -y).</summary>
    public Vec2 Rotate180() => new(-X, -Y);

    /// <summary>Rotates 270 degrees CCW (90 degrees CW): (x, y) -> (y, -x).</summary>
    public Vec2 Rotate270() => new(Y, -X);

    public static float Distance(Vec2 a, Vec2 b) => (a - b).Length;
    public static float Dot(Vec2 a, Vec2 b) => a.X * b.X + a.Y * b.Y;

    public static Vec2 operator +(Vec2 a, Vec2 b) => new(a.X + b.X, a.Y + b.Y);
    public static Vec2 operator -(Vec2 a, Vec2 b) => new(a.X - b.X, a.Y - b.Y);
    public static Vec2 operator *(Vec2 a, float s) => new(a.X * s, a.Y * s);
    public static Vec2 operator *(float s, Vec2 a) => new(a.X * s, a.Y * s);
    public static Vec2 operator /(Vec2 a, float s) => new(a.X / s, a.Y / s);
}

/// <summary>
/// 3D floating-point vector in Y-up world space.
/// </summary>
public readonly record struct Vec3(float X, float Y, float Z)
{
    public static readonly Vec3 Zero = new(0f, 0f, 0f);
    public static readonly Vec3 One = new(1f, 1f, 1f);
    public static readonly Vec3 Up = new(0f, 1f, 0f);

    public float LengthSq => X * X + Y * Y + Z * Z;
    public float Length => MathF.Sqrt(LengthSq);

    public Vec3 Normalized()
    {
        float len = Length;
        return len > 1e-8f ? new Vec3(X / len, Y / len, Z / len) : Up;
    }

    public static float Dot(Vec3 a, Vec3 b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;

    public static Vec3 Cross(Vec3 a, Vec3 b) => new(
        a.Y * b.Z - a.Z * b.Y,
        a.Z * b.X - a.X * b.Z,
        a.X * b.Y - a.Y * b.X);

    public static Vec3 Lerp(Vec3 a, Vec3 b, float t) => a + (b - a) * t;

    public static Vec3 operator +(Vec3 a, Vec3 b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
    public static Vec3 operator -(Vec3 a, Vec3 b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
    public static Vec3 operator -(Vec3 a) => new(-a.X, -a.Y, -a.Z);
    public static Vec3 operator *(Vec3 a, float s) => new(a.X * s, a.Y * s, a.Z * s);
    public static Vec3 operator *(float s, Vec3 a) => new(a.X * s, a.Y * s, a.Z * s);
    public static Vec3 operator /(Vec3 a, float s) => new(a.X / s, a.Y / s, a.Z / s);
}

/// <summary>
/// 4D vector used for bilinear corner weights (ts) and packed tangents (xyz + concavity w).
/// </summary>
public readonly record struct Vec4(float X, float Y, float Z, float W)
{
    public static readonly Vec4 Zero = new(0f, 0f, 0f, 0f);
}

/// <summary>
/// Column-major 4x4 affine matrix matching UnityEngine.Matrix4x4 semantics for Square.m0..m3 frames.
/// </summary>
public readonly struct Mat4x4
{
    public readonly Vec3 Col0;
    public readonly Vec3 Col1;
    public readonly Vec3 Col2;
    public readonly Vec3 Col3;

    public Mat4x4(Vec3 col0, Vec3 col1, Vec3 col2, Vec3 col3)
    {
        Col0 = col0;
        Col1 = col1;
        Col2 = col2;
        Col3 = col3;
    }

    public static Mat4x4 Identity => new(
        new Vec3(1f, 0f, 0f),
        new Vec3(0f, 1f, 0f),
        new Vec3(0f, 0f, 1f),
        Vec3.Zero);

    /// <summary>Transforms a 3D point including translation (w = 1).</summary>
    public Vec3 MultiplyPoint(Vec3 p) =>
        Col0 * p.X + Col1 * p.Y + Col2 * p.Z + Col3;

    /// <summary>Transforms a 3D direction vector ignoring translation (w = 0).</summary>
    public Vec3 MultiplyVector(Vec3 v) =>
        Col0 * v.X + Col1 * v.Y + Col2 * v.Z;
}

/// <summary>
/// Quantized 3-component signed byte vector (SbyteFloat3 in ModuleMesh).
/// Encodes [-maxRange, +maxRange] in 3 bytes instead of 12 bytes.
/// </summary>
public readonly record struct SbyteFloat3(sbyte X, sbyte Y, sbyte Z)
{
    public static SbyteFloat3 Pack(Vec3 v, float scale = 127f) => new(
        (sbyte)Math.Clamp((int)MathF.Round(v.X * scale), -127, 127),
        (sbyte)Math.Clamp((int)MathF.Round(v.Y * scale), -127, 127),
        (sbyte)Math.Clamp((int)MathF.Round(v.Z * scale), -127, 127));

    public Vec3 Unpack(float invScale = 1f / 127f) =>
        new(X * invScale, Y * invScale, Z * invScale);
}

/// <summary>
/// Quantized 2-component unsigned byte vector (matches ByteFloat2 for UVs in [0, 1]).
/// </summary>
public readonly record struct ByteFloat2(byte X, byte Y)
{
    public static ByteFloat2 Pack(Vec2 uv) => new(
        (byte)Math.Clamp((int)MathF.Round(uv.X * 255f), 0, 255),
        (byte)Math.Clamp((int)MathF.Round(uv.Y * 255f), 0, 255));

    public Vec2 Unpack() => new(X / 255f, Y / 255f);
}

/// <summary>
/// Deterministic integer spatial hash helpers for tie-breaking and procedural variety.
/// </summary>
public static class SpatialHash
{
    public static uint Hash3(int x, int y, int z, int seed = 0)
    {
        unchecked
        {
            uint h = (uint)(x * 374761393 + y * 668265263 + z * 2147483647 + seed * 1274126177);
            h = (h ^ (h >> 13)) * 1274126177u;
            return h ^ (h >> 16);
        }
    }

    public static float Hash01(int x, int y, int z, int seed = 0) =>
        (Hash3(x, y, z, seed) & 0xFFFFFF) / (float)0x1000000;
}
