using System;
using System.Collections.Generic;
using CairnMultiplayerMod.Internal.Diagnostics;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace CairnMultiplayerMod.Internal.UI.Sketch;

/// <summary>
/// The panel's motion: what grows under the pointer, what the cursor bar lights up, what fades in.
///
/// Everything is driven from the panel's own per-frame tick rather than from components on
/// the objects. Adding a MonoBehaviour under IL2CPP means registering a type with the
/// runtime, and hover state would still have to be tracked somewhere; a dozen rectangle
/// tests per frame costs less and keeps the whole behaviour readable in one file.
/// </summary>
internal static class SketchMotion
{
    private const float HoverScale = 1.05f;
    private const float PressScale = 0.975f;
    private const float ScaleSpeed = 14f;
    private const float FadeSpeed = 6f;

    private sealed class Tracked
    {
        internal RectTransform Target;
        internal float Current = 1f;

        /// <summary>
        /// The scale the element was built with, mirroring included: the kit makes a right
        /// arrow by flipping a left one on X, and scaling from Vector3.one would quietly turn
        /// it back around.
        /// </summary>
        internal Vector3 BaseScale = Vector3.one;
        internal Selectable Control;
        internal List<Accented> Accents;

        /// <summary>Set for rows. They are lit by Cairn's own cursor bar and keep their size:
        /// a row hundreds of pixels wide barely reads a few percent of scale.</summary>
        internal Image Cursor;
    }

    /// <summary>
    /// A label or icon that changes colour with its element. The cursor bar is light, so
    /// whatever sits on a row has to turn dark while the bar is under it.
    /// </summary>
    private sealed class Accented
    {
        internal Graphic Graphic;
        internal Color Idle, Active;
    }

    private sealed class Fade
    {
        internal CanvasGroup Group;
        internal RectTransform Scaled;
        internal float Progress;
        internal float From;
    }

    private static readonly List<Tracked> Tracked_ = new();
    private static readonly List<Fade> Fades = new();

    /// <summary>Follows an element with the cursor and the controller focus.</summary>
    internal static void Track(GameObject go)
    {
        var rect = go != null ? go.GetComponent<RectTransform>() : null;
        if (rect == null) return;
        Tracked_.Add(new Tracked
        {
            Target = rect,
            BaseScale = rect.localScale,
            Control = go.GetComponent<Selectable>(),
        });
    }

    /// <summary>
    /// Promotes a tracked element to a row: the game's cursor bar fades in behind its
    /// content while it is hovered or focused. The bar is built here so a caller only has
    /// to say which elements are rows.
    /// </summary>
    internal static void CursorRow(GameObject owner)
    {
        var rect = owner != null ? owner.GetComponent<RectTransform>() : null;
        if (rect == null) return;

        foreach (var tracked in Tracked_)
        {
            if (tracked.Target != rect) continue;
            tracked.Cursor = BuildCursor(owner);
            return;
        }
    }

    private static Image BuildCursor(GameObject owner)
    {
        var bar = SketchUiKit.Make("Cursor", owner.transform);
        SketchUiKit.Stretch(bar);
        var image = SketchUiKit.Sliced(bar, GameUiAssetLibrary.RowBg, new Color(1f, 1f, 1f, 0f));
        // Behind everything the row already holds, and whatever it is given afterwards.
        bar.transform.SetAsFirstSibling();
        return image;
    }

    /// <summary>
    /// Turns <paramref name="graphic"/> to <paramref name="active"/> while
    /// <paramref name="owner"/> is hovered or focused. The element must already be tracked,
    /// which every button is.
    /// </summary>
    internal static void Accent(GameObject owner, Graphic graphic, Color active)
    {
        if (owner == null || graphic == null) return;
        var rect = owner.GetComponent<RectTransform>();
        if (rect == null) return;

        foreach (var tracked in Tracked_)
        {
            if (tracked.Target != rect) continue;
            (tracked.Accents ??= new List<Accented>()).Add(
                new Accented { Graphic = graphic, Idle = graphic.color, Active = active });
            return;
        }
    }

    /// <summary>
    /// Fades a group in, optionally lifting it from a slightly smaller scale. Used for the
    /// panel opening and for every screen change, so a new screen arrives instead of
    /// replacing the old one between two frames.
    /// </summary>
    internal static void FadeIn(CanvasGroup group, RectTransform scaled = null, float fromScale = 1f)
    {
        if (group == null) return;
        group.alpha = 0f;
        if (scaled != null) scaled.localScale = Vector3.one * fromScale;
        Fades.Add(new Fade { Group = group, Scaled = scaled, Progress = 0f, From = fromScale });
    }

    /// <summary>Drops every tracked element. Called whenever the panel rebuilds a screen:
    /// the objects behind these handles are destroyed a frame later.</summary>
    internal static void Clear()
    {
        Tracked_.Clear();
        Fades.Clear();
    }

    /// <summary>
    /// Decoration must never cost the panel. The host wrapper drops the whole native panel
    /// for its fallback on any exception raised from a tick, so anything that goes wrong in
    /// here is swallowed and reported once instead.
    /// </summary>
    internal static void Tick(float dt)
    {
        if (dt <= 0f) dt = Time.unscaledDeltaTime;
        try
        {
            TickFades(dt);
            TickHover(dt);
        }
        catch (Exception exception)
        {
            if (_failureLogged) return;
            _failureLogged = true;
            ModLog.Warning($"[Panel] Motion disabled after an error: {exception.Message}");
            Clear();
        }
    }

    private static bool _failureLogged;
    private static bool _hoverLogged;

    private static void TickFades(float dt)
    {
        for (var index = Fades.Count - 1; index >= 0; index--)
        {
            var fade = Fades[index];
            if (fade.Group == null) { Fades.RemoveAt(index); continue; }

            fade.Progress = Mathf.Min(1f, fade.Progress + dt * FadeSpeed);
            // Ease out: the last frames of a fade are the ones the eye reads as motion.
            var eased = 1f - (1f - fade.Progress) * (1f - fade.Progress);
            fade.Group.alpha = eased;
            if (fade.Scaled != null)
                fade.Scaled.localScale = Vector3.one * Mathf.Lerp(fade.From, 1f, eased);

            if (fade.Progress >= 1f) Fades.RemoveAt(index);
        }
    }

    private static void TickCursor(Tracked tracked, bool active, float dt)
    {
        var colour = tracked.Cursor.color;
        colour.a = Mathf.Lerp(colour.a, active ? 1f : 0f, Mathf.Min(1f, dt * ScaleSpeed));
        tracked.Cursor.color = colour;
    }

    private static void TickScale(Tracked tracked, bool active, bool pressed, float dt)
    {
        var wanted = !active ? 1f : pressed ? PressScale : HoverScale;
        tracked.Current = Mathf.Lerp(tracked.Current, wanted, Mathf.Min(1f, dt * ScaleSpeed));
        tracked.Target.localScale = tracked.BaseScale * tracked.Current;
    }

    /// <summary>
    /// Proof the pointer is reaching the panel at all. Without it, a hover that never fires
    /// is indistinguishable from one that is simply too subtle to notice.
    /// </summary>
    private static void LogFirstHover()
    {
        if (_hoverLogged) return;
        _hoverLogged = true;
        ModLog.Debug("[Panel] Pointer hover detected on a panel element");
    }

    private static void TickAccents(Tracked tracked, bool active, float dt)
    {
        if (tracked.Accents == null) return;
        for (var index = tracked.Accents.Count - 1; index >= 0; index--)
        {
            var accented = tracked.Accents[index];
            if (accented.Graphic == null) { tracked.Accents.RemoveAt(index); continue; }
            accented.Graphic.color = Color.Lerp(accented.Graphic.color,
                active ? accented.Active : accented.Idle, Mathf.Min(1f, dt * ScaleSpeed));
        }
    }

    private static void TickHover(float dt)
    {
        if (Tracked_.Count == 0) return;

        var mouse = Mouse.current;
        var pointer = mouse != null ? (Vector2?)mouse.position.ReadValue() : null;
        var pressed = mouse != null && mouse.leftButton.isPressed;
        // A still mouse must not steal focus back from the controller, so the pointer only
        // claims it on the frames it actually moves.
        var pointerMoved = mouse != null && mouse.delta.ReadValue().sqrMagnitude > 0.01f;
        var eventSystem = UnityEngine.EventSystems.EventSystem.current;
        var focused = eventSystem != null ? eventSystem.currentSelectedGameObject : null;

        for (var index = Tracked_.Count - 1; index >= 0; index--)
        {
            var tracked = Tracked_[index];
            if (tracked.Target == null) { Tracked_.RemoveAt(index); continue; }

            // A row that cannot be chosen (a full lobby, a form while connecting) must not
            // light up as if it could.
            var enabled = tracked.Control == null || tracked.Control.IsInteractable();
            var under = enabled && pointer.HasValue && RectTransformUtility.RectangleContainsScreenPoint(
                tracked.Target, pointer.Value, null);
            // The controller gets the same feedback as the mouse: whatever has focus is what
            // the player is about to activate. Hovering also moves that focus, so the two
            // never light up two different elements at once.
            var go = tracked.Target.gameObject;
            if (under && pointerMoved && eventSystem != null && focused != go)
            {
                eventSystem.SetSelectedGameObject(go);
                focused = go;
            }

            var active = under || (enabled && focused != null && focused == go);
            if (under) LogFirstHover();

            if (tracked.Cursor != null) TickCursor(tracked, active, dt);
            else TickScale(tracked, active, pressed && under, dt);
            TickAccents(tracked, active, dt);
        }
    }
}
