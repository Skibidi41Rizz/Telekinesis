using System;

namespace Telekinesis
{
    /// <summary>Простая структура, чтобы математику пружины можно было проверить без игры.</summary>
    public struct Vec3
    {
        public float X, Y, Z;

        public Vec3(float x, float y, float z) { X = x; Y = y; Z = z; }

        public float Magnitude { get { return (float)Math.Sqrt(X * X + Y * Y + Z * Z); } }

        public static Vec3 operator +(Vec3 a, Vec3 b) { return new Vec3(a.X + b.X, a.Y + b.Y, a.Z + b.Z); }
        public static Vec3 operator -(Vec3 a, Vec3 b) { return new Vec3(a.X - b.X, a.Y - b.Y, a.Z - b.Z); }
        public static Vec3 operator *(Vec3 a, float k) { return new Vec3(a.X * k, a.Y * k, a.Z * k); }
        public static Vec3 operator /(Vec3 a, float k) { return new Vec3(a.X / k, a.Y / k, a.Z / k); }

        public static Vec3 ClampMagnitude(Vec3 v, float max)
        {
            float m = v.Magnitude;
            return m > max && m > 0f ? v * (max / m) : v;
        }
    }

    /// <summary>Пружинная PD-сила: устойчиво, с демпфированием и без телепортов.</summary>
    public static class Spring
    {
        public static Vec3 Acceleration(Vec3 target, Vec3 position, Vec3 velocity, Vec3 handVelocity,
            float gain, float response, float maxAcceleration, float gravityCompensation)
        {
            Vec3 wanted = Vec3.ClampMagnitude((target - position) * gain, 18f) + handVelocity;
            Vec3 accel = (wanted - velocity) / response;
            return Vec3.ClampMagnitude(accel, maxAcceleration) + new Vec3(0f, gravityCompensation, 0f);
        }
    }
}
