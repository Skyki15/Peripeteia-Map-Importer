using UnityEngine;
using Object = UnityEngine.Object;

namespace MapImporter;

/// <summary>
/// The arena's rain, kept out of closed rooms. The drops do stop at a roof, but the game stops each one a distance above
/// it that depends on the drop's size (ten times the size: 0.8 to 2 m), and shows its splash 1.8 m below that place. So
/// the splashes of small drops came out up to a metre below the top of the roof: inside the room, under most ceilings.
/// With drops of one size every splash is where the roof or the ground is.
/// </summary>
internal static class Rain
{
    /// <summary>A drop of this size stops 1.83 m above what it hits, so its splash is 3 cm above it.</summary>
    private const float DropSize = 0.183f;

    /// <summary>Before the game starts: it makes all its clouds as copies of the one in the level.</summary>
    public static void Prepare()
    {
        foreach (var rain in Object.FindObjectsOfType<RainFollow>())
            foreach (var cloud in rain.GetComponentsInChildren<ParticleSystem>(true))
                if (cloud.name == "RainParticle") Fit(cloud);
    }

    /// <summary>Once they are made: all of them again, in case the game made some another way. Says what it found.</summary>
    public static void Check()
    {
        int clouds = 0;
        string before = "none", after = "none";
        foreach (var rain in Object.FindObjectsOfType<RainFollow>())
        {
            var all = rain.rains;
            for (int i = 0; all is not null && i < all.Count; i++)
            {
                var cloud = all[i];
                if (!Util.Alive(cloud)) continue;
                if (clouds == 0) Util.Try("Reading the rain", () => before = Size(cloud));
                Fit(cloud);
                if (clouds == 0) Util.Try("Reading the rain", () => after = Size(cloud));
                clouds++;
            }
        }
        Plugin.L.LogInfo($"Rain: {clouds} clouds, drop size {before}, now {after} (wanted {DropSize:0.###}).");
    }

    /// <summary>
    /// Both ends of the range, not just ParticleSystem.startSize: that one only moves the upper end, and the small drops
    /// are the ones that splash inside.
    /// </summary>
    private static void Fit(ParticleSystem cloud)
    {
        var main = cloud.main;
        var size = main.startSize;
        size.m_ConstantMin = DropSize;
        size.m_ConstantMax = DropSize;
        main.startSize = size;
    }

    private static string Size(ParticleSystem cloud)
    {
        var size = cloud.main.startSize;
        return size.m_Mode == ParticleSystemCurveMode.Constant ? $"{size.m_ConstantMax:0.###}" : $"{size.m_ConstantMin:0.###} to {size.m_ConstantMax:0.###}";
    }
}
