using System.Collections.Generic;
using CairnMultiplayerMod.Internal.Game;
using UnityEngine;
using static CairnMultiplayerMod.Internal.UI.Sketch.SketchShapes;

namespace CairnMultiplayerMod.Internal.UI.Sketch;

/// <summary>
/// The radial menu's pictograms, drawn by the mod because Cairn has none for these actions.
/// Each is a set of strokes on a 48-unit grid, as in the design canvas.
/// </summary>
internal static class RadialMenuIcons
{
    private const float GridUnits = 48f;
    private const float StrokeUnits = 2.6f;
    private const int TextureSize = 128;

    private static readonly Dictionary<ControllerShortcut, Sprite> Painted = new();

    /// <summary>The pictogram for <paramref name="shortcut"/>, or null when it has none.</summary>
    internal static Sprite For(ControllerShortcut shortcut)
    {
        if (Painted.TryGetValue(shortcut, out var sprite) && sprite != null) return sprite;
        var lines = LinesFor(shortcut);
        if (lines == null) return null;
        sprite = Strokes(TextureSize, GridUnits, StrokeUnits, lines);
        Painted[shortcut] = sprite;
        return sprite;
    }

    private static Vector2[][] LinesFor(ControllerShortcut shortcut) => shortcut switch
    {
        // Two climbers, shoulder to shoulder.
        ControllerShortcut.TogglePanel => new[]
        {
            Circle(17f, 15f, 6f), Arc(17f, 39f, 12f, 180f, 360f),
            Circle(33f, 17f, 5f), Arc(31f, 39f, 12f, 270f, 360f),
        },
        // A coiled rope with its loose end.
        ControllerShortcut.ToggleRope => new[]
        {
            Circle(22f, 24f, 15f), Circle(22f, 24f, 9f), Circle(22f, 24f, 3f),
            new[] { new Vector2(37f, 24f), new Vector2(41f, 30f), new Vector2(42f, 41f) },
        },
        // A map pin.
        ControllerShortcut.PlacePing => new[]
        {
            Arc(24f, 20f, 14f, 180f, 360f),
            new[] { new Vector2(10f, 20f), new Vector2(14f, 30f), new Vector2(24f, 44f), new Vector2(34f, 30f), new Vector2(38f, 20f) },
            Circle(24f, 20f, 5f),
        },
        // A name tag over a head.
        ControllerShortcut.ToggleNames => new[]
        {
            Rectangle(8f, 5f, 32f, 13f),
            new[] { new Vector2(21f, 18f), new Vector2(24f, 22f), new Vector2(27f, 18f) },
            Circle(24f, 30f, 5f), Arc(24f, 44f, 10f, 180f, 360f),
        },
        // A crate being lifted.
        ControllerShortcut.PickupSharedItem => new[]
        {
            Rectangle(9f, 24f, 30f, 18f),
            new[] { new Vector2(9f, 31f), new Vector2(39f, 31f) },
            new[] { new Vector2(24f, 19f), new Vector2(24f, 4f) },
            new[] { new Vector2(17f, 11f), new Vector2(24f, 4f), new Vector2(31f, 11f) },
        },
        _ => null,
    };
}
