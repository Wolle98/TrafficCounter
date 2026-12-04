using OpenCvSharp;
using TrafficCounter.Counting;
using TrafficCounter.Vision;

namespace TrafficCounter.Pipeline;

/// <summary>
/// Lets the camera model follow a camera that was turned on its mount (ADR-0070): the features of the drift reference
/// (ADR-0019), found again in a current image, give the new orientation. To be called before the drift reference is
/// renewed, since the reference holds the image the camera model belongs to.
/// </summary>
public static class CameraFollower
{
    /// <summary>
    /// The camera model in the orientation of <paramref name="image"/>, or the reason why it cannot be told. Null if
    /// the site has no camera model or there is no drift reference: nothing to follow.
    /// </summary>
    /// <param name="image">Full camera image, as the drift reference was made from.</param>
    public static CameraRefit? Follow(SiteOptions site, Mat image, DriftReference? reference, CameraRefitSettings? settings = null)
    {
        if (site.Camera is null || reference is null)
        {
            return null;
        }

        CameraModel model = site.Camera.Model.ForFrame(image.Width, image.Height);
        if (image.Width != reference.ImageWidth || image.Height != reference.ImageHeight)
        {
            return Failed($"the drift reference is for images of {reference.ImageWidth}x{reference.ImageHeight}, this one has {image.Width}x{image.Height}");
        }

        if (Math.Abs(((double)image.Width / image.Height) - (model.ReferenceWidth / model.ReferenceHeight)) > 0.01
            || model.CropTop != 0 || model.CropHeight != 1)
        {
            return Failed("the image is not the full camera image the camera model was fitted in");
        }

        IReadOnlyList<(Point2f From, Point2f To)> matches = DriftMonitor.Matches(image, reference);
        return CameraRefitter.Rotation(model, [.. matches.Select(m => new PointPair(m.From.X, m.From.Y, m.To.X, m.To.Y))], settings);
    }

    /// <summary>Takes the new orientation into the site options.</summary>
    public static void Apply(SiteOptions site, CameraRefit refit)
    {
        if (site.Camera is null || refit.Model is null)
        {
            throw new InvalidOperationException("There is no camera model or no new orientation.");
        }

        site.Camera.Rotation = [.. refit.Model.Rotation];
    }

    /// <summary>One line for the operator: how far the camera turned and how well the points fit.</summary>
    public static string Describe(CameraRefit refit) => refit.Succeeded
        ? FormattableString.Invariant(
            $"camera turned by {refit.AngleDegrees:0.00} degrees (image centre {refit.ShiftX:+0.0;-0.0} / {refit.ShiftY:+0.0;-0.0} px), {refit.Inliers} of {refit.Pairs} points agree, {refit.RmsBefore:0.0} px before and {refit.RmsAfter:0.0} px after")
        : $"not followed: {refit.Failure}";

    /// <summary>
    /// By how many percent a speed measured with the old orientation is off, for a vehicle driving 10 m past the
    /// model's origin at this distance from the far road edge: what following is worth.
    /// </summary>
    public static double SpeedErrorPercent(CameraModel old, CameraModel turned, double across)
    {
        double[] seen = new double[2];
        for (int i = 0; i < 2; i++)
        {
            (double x, double y, double z) = turned.OnRoad(i == 0 ? -5 : 5, across);
            if (turned.Project(x, y, z) is not { } pixel)
            {
                return double.NaN;
            }

            seen[i] = old.ToRoad(pixel.X, pixel.Y).Along;
        }

        return ((seen[1] - seen[0]) / 10 - 1) * 100;
    }

    private static CameraRefit Failed(string reason) => new(null, reason, 0, 0, 0, 0, 0, 0, 0);
}
