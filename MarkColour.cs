using System;

namespace MapImporter;

/// <summary>
/// The colour that turns the game's sand marks into marks of another ground. The game paints a mark with a picture of
/// orange sand times a colour of its own: with the ground's colour divided by the sand's it comes out in the ground's.
/// </summary>
internal static class MarkColour
{
    // The sand in the game's picture (sandHole1), as amounts of light. Measured in the game too: what is seen of a mark is
    // this picture times the "Hole Color", in the sun and in the shade; the darker picture (sandHole) isn't seen at all.
    private static readonly float[] Sand = { 0.678f, 0.374f, 0.143f };

    // A bullet throws up the darker earth below. A step only smooths the ground: any darker and it's a trail of dots.
    private const float Shot = 0.6f, Step = 0.9f;

    /// <summary>The colour for a mark in a ground of this colour (amounts of light), as a picture has it.</summary>
    public static float[] For(float[] ground, bool step)
    {
        var c = new float[3];
        for (int i = 0; i < 3; i++) c[i] = Seen(ground[i] * (step ? Step : Shot) / Sand[i]);
        return c;
    }

    /// <summary>A picture's value (0 to 1) as an amount of light.</summary>
    public static float Light(float seen) => seen <= 0.04045f ? seen / 12.92f : MathF.Pow((seen + 0.055f) / 1.055f, 2.4f);

    /// <summary>The other way round.</summary>
    public static float Seen(float light) => light <= 0.0031308f ? light * 12.92f : 1.055f * MathF.Pow(light, 1f / 2.4f) - 0.055f;
}
