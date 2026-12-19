using System;
using Telekinesis;

class Program
{
    static int Main()
    {
        const float dt = 1f / 90f, gain = 8f, response = 0.08f, maxAccel = 120f, comp = 0.9f * 9.81f;
        Vec3 target = new Vec3(0f, 1.5f, 0f), pos = new Vec3(), vel = new Vec3();
        for (int i = 0; i < 270; i++)
        {
            Vec3 a = Spring.Acceleration(target, pos, vel, new Vec3(), gain, response, maxAccel, comp);
            a.Y -= 9.81f; // настоящая гравитация
            vel = vel + a * dt;
            pos = pos + vel * dt;
        }
        float err = (target - pos).Magnitude;
        Console.WriteLine("error after 3s = " + err.ToString("F3"));
        return float.IsNaN(err) || err > 0.05f ? 1 : 0;
    }
}
