using System;
using System.Collections.Generic;
using UnityEngine;

namespace CairnMultiplayerMod.Internal.UI.Sketch;

/// <summary>
/// White shapes painted into textures once, for UI that Cairn has no sprite for. Each edge is
/// softened over one texture pixel so the shapes stay clean when the canvas scales them.
/// </summary>
internal static class SketchShapes
{
    private const int CircleSegments = 40;

    /// <summary>A full disc touching the texture's edges.</summary>
    internal static Sprite Disc(int size)
    {
        var radius = size / 2f - 1f;
        return Paint(size, (x, y) => Fill(Mathf.Sqrt(x * x + y * y) - radius));
    }

    /// <summary>A ring touching the texture's edges, <paramref name="width"/> pixels wide.</summary>
    internal static Sprite Ring(int size, float width)
    {
        var radius = size / 2f - 1f - width / 2f;
        return Paint(size, (x, y) => Stroke(Mathf.Sqrt(x * x + y * y) - radius, width));
    }

    /// <summary>
    /// One sector of a ring, centred on straight up. Radii and the stroke width are fractions
    /// of the texture's half size; <paramref name="halfAngle"/> is in degrees.
    /// </summary>
    internal static Sprite Sector(int size, float inner, float outer, float halfAngle, float strokeWidth)
    {
        var half = size / 2f - 1f;
        var innerPixels = inner * half;
        var outerPixels = outer * half;
        var limit = halfAngle * Mathf.Deg2Rad;
        var stroke = strokeWidth * half;
        return Paint(size, (x, y) =>
        {
            var radius = Mathf.Sqrt(x * x + y * y);
            var radial = Mathf.Max(innerPixels - radius, radius - outerPixels);
            var angular = (Mathf.Abs(Mathf.Atan2(x, y)) - limit) * radius;
            var distance = Mathf.Max(radial, angular);
            return stroke > 0f ? Stroke(distance + stroke / 2f, stroke) : Fill(distance);
        });
    }

    /// <summary>
    /// Strokes drawn on a square grid of <paramref name="units"/> units, like an SVG viewBox
    /// with y pointing down, each <paramref name="width"/> units wide.
    /// </summary>
    internal static Sprite Strokes(int size, float units, float width, IReadOnlyList<Vector2[]> lines)
    {
        var scale = size / units;
        var segments = new List<(Vector2 From, Vector2 To)>();
        foreach (var line in lines)
            for (var i = 1; i < line.Length; i++)
                segments.Add((ToPixels(line[i - 1]), ToPixels(line[i])));

        return Paint(size, (x, y) =>
        {
            var point = new Vector2(x, y);
            var nearest = float.MaxValue;
            foreach (var (from, to) in segments)
                nearest = Mathf.Min(nearest, DistanceToSegment(point, from, to));
            return Stroke(nearest, width * scale);
        });

        Vector2 ToPixels(Vector2 unit) => new((unit.x - units / 2f) * scale, (units / 2f - unit.y) * scale);
    }

    /// <summary>A circle or part of one as a polyline, angles in degrees with y pointing down.</summary>
    internal static Vector2[] Arc(float centreX, float centreY, float radius, float fromDegrees, float toDegrees)
    {
        var count = Mathf.Max(2, Mathf.CeilToInt(CircleSegments * Mathf.Abs(toDegrees - fromDegrees) / 360f));
        var points = new Vector2[count + 1];
        for (var i = 0; i <= count; i++)
        {
            var angle = Mathf.Lerp(fromDegrees, toDegrees, (float)i / count) * Mathf.Deg2Rad;
            points[i] = new Vector2(centreX + radius * Mathf.Cos(angle), centreY + radius * Mathf.Sin(angle));
        }
        return points;
    }

    internal static Vector2[] Circle(float centreX, float centreY, float radius)
        => Arc(centreX, centreY, radius, 0f, 360f);

    internal static Vector2[] Rectangle(float x, float y, float width, float height)
        => new[]
        {
            new Vector2(x, y), new Vector2(x + width, y), new Vector2(x + width, y + height),
            new Vector2(x, y + height), new Vector2(x, y),
        };

    private static float Fill(float distance) => Mathf.Clamp01(0.5f - distance);

    private static float Stroke(float distance, float width) => Mathf.Clamp01(width / 2f + 0.5f - Mathf.Abs(distance));

    private static float DistanceToSegment(Vector2 point, Vector2 from, Vector2 to)
    {
        var along = to - from;
        var length = along.sqrMagnitude;
        var t = length > 0f ? Mathf.Clamp01(Vector2.Dot(point - from, along) / length) : 0f;
        return Vector2.Distance(point, from + along * t);
    }

    /// <summary>
    /// Fills a white texture whose alpha is <paramref name="coverage"/> at each pixel, given
    /// relative to the texture's centre with y pointing up.
    /// </summary>
    private static Sprite Paint(int size, Func<float, float, float> coverage)
    {
        var texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear,
        };
        var pixels = new Color32[size * size];
        var centre = (size - 1) / 2f;
        for (var row = 0; row < size; row++)
        for (var column = 0; column < size; column++)
        {
            var alpha = coverage(column - centre, row - centre);
            pixels[row * size + column] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(255f * alpha));
        }
        texture.SetPixels32(pixels);
        texture.Apply();
        return Sprite.Create(texture, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f));
    }
}
