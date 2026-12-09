namespace CairnMultiplayerMod.Internal.UI.Sketch;

/// <summary>
/// Frozen layout values (frame + content area) that align the navy background inside the
/// asymmetric sketch frame. All in reference pixels (CanvasScaler 1920x1080).
/// </summary>
internal static class SketchLayout
{
    public const float FrameL = 26f;
    public const float FrameR = 22f;
    public const float FrameT = 30f;
    public const float FrameB = 18f;

    public const float ContentL = -20f;
    public const float ContentR = -4f;
    public const float ContentT = 84f;
    public const float ContentB = -4f;

    /// <summary>The canvas scaler matches height, so this is the canvas height at any resolution.</summary>
    public const float ReferenceHeight = 1080f;

    // Content sizes and positions of the two panel shapes: a narrow one docked on the left
    // for the short screens, a wide centred one for the screens that compare things.
    public const float NarrowWidth = 680f;
    public const float NarrowHeight = 546f;
    public const float NarrowLeft = 120f;
    public const float NarrowTop = 200f;
    public const float WideWidth = 1600f;
    public const float WideHeight = 790f;
    public const float WideTop = 130f;

    /// <summary>Room kept on each side of the wide panel before it is scaled down to fit.</summary>
    public const float MinSideMargin = 40f;

    public const float TitleHeight = 124f;
    public const float BodyTop = 128f;
    public const float FooterInset = 120f;
}
