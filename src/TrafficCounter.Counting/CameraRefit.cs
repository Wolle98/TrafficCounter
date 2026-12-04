namespace TrafficCounter.Counting;

/// <summary>A fixed point of the scene before and after the camera moved, in frame pixels.</summary>
public readonly record struct PointPair(double FromX, double FromY, double ToX, double ToY);

/// <summary>Limits for following a camera movement with the camera model (ADR-0070).</summary>
public sealed record CameraRefitSettings
{
    /// <summary>
    /// Pairs within this many pixels of the fitted rotation count as agreeing with it. Features found again in other
    /// light sit one to two pixels off.
    /// </summary>
    public double InlierPixels { get; init; } = 3;

    /// <summary>Fewer agreeing pairs give no result.</summary>
    public int MinInliers { get; init; } = 15;

    /// <summary>A smaller share of agreeing pairs gives no result: the pairs do not describe one rotation.</summary>
    public double MinInlierRatio { get; init; } = 0.4;

    /// <summary>
    /// From this many agreeing pairs on, their share no longer matters: a live image gives several hundred pairs, many
    /// of them a similar feature next to the right one, and a hundred that agree are not chance.
    /// </summary>
    public int EnoughInliers { get; init; } = 100;

    /// <summary>Largest remaining error (root mean square, pixels) of the agreeing pairs.</summary>
    public double MaxRmsPixels { get; init; } = 2.2;

    /// <summary>Random pairs tried to find the rotation among wrong matches.</summary>
    public int Samples { get; init; } = 300;
}

/// <summary>
/// Result of <see cref="CameraRefitter.Rotation"/>. <see cref="Model"/> is null if the pairs do not describe a
/// rotation well enough; <see cref="Failure"/> then says why.
/// </summary>
/// <param name="Model">The camera model in the new orientation.</param>
/// <param name="Failure">Why there is no model.</param>
/// <param name="Pairs">Pairs given.</param>
/// <param name="Inliers">Pairs agreeing with the rotation.</param>
/// <param name="RmsBefore">Error of the agreeing pairs with the old orientation, pixels: how far the image moved.</param>
/// <param name="RmsAfter">Error of the agreeing pairs with the new orientation, pixels.</param>
/// <param name="AngleDegrees">Angle between the old and the new orientation.</param>
/// <param name="ShiftX">Where the scene at the image centre moved to, x in pixels.</param>
/// <param name="ShiftY">The same, y in pixels.</param>
public sealed record CameraRefit(
    CameraModel? Model,
    string? Failure,
    int Pairs,
    int Inliers,
    double RmsBefore,
    double RmsAfter,
    double AngleDegrees,
    double ShiftX,
    double ShiftY)
{
    public bool Succeeded => Model is not null;
}

/// <summary>
/// Follows a small camera movement with the camera model (ADR-0070). A camera on its mount turns, it does not change
/// its place; then every fixed point of the scene keeps its direction from the camera, and its old and new image
/// position give the new orientation. Lens, position and road stay as fitted. No OpenCV: the pairs come from outside.
/// </summary>
public static class CameraRefitter
{
    private const double Far = 1000; // meters along a direction: far enough that only the direction counts
    private const double Behind = 1e4; // residual of a point that ended up behind the camera

    /// <summary>
    /// The orientation with which the scene points seen at the pairs' old positions appear at their new positions.
    /// Wrong pairs are sorted out: the rotation most pairs agree on is taken (RANSAC over two pairs each).
    /// </summary>
    /// <param name="model">Camera model of the old orientation, for the frame size the pairs are in (<see cref="CameraModel.ForFrame"/>).</param>
    public static CameraRefit Rotation(CameraModel model, IReadOnlyList<PointPair> pairs, CameraRefitSettings? settings = null)
    {
        settings ??= new CameraRefitSettings();
        if (model.FrameWidth <= 0 || model.FrameHeight <= 0)
        {
            throw new ArgumentException("The camera model needs the frame size (ForFrame).", nameof(model));
        }

        if (pairs.Count < settings.MinInliers)
        {
            return Failed($"only {pairs.Count} matching points, {settings.MinInliers} are needed", pairs.Count, 0);
        }

        var fit = new Fit(model, pairs);
        double[] start = [model.Rotation[0], model.Rotation[1], model.Rotation[2]];
        int[] all = [.. Enumerable.Range(0, pairs.Count)];

        // Candidates: no movement, the fit over all pairs (right if hardly any pair is wrong), and random pairs.
        double[] best = start;
        int bestCount = fit.Inliers(start, settings.InlierPixels).Length;
        Consider(fit.Solve(start, all, 20));
        var random = new Random(20261113);
        double minDistance = 0.1 * model.FrameWidth;
        for (int sample = 0; sample < settings.Samples && bestCount < 0.9 * pairs.Count; sample++)
        {
            int a = random.Next(pairs.Count);
            int b = random.Next(pairs.Count);
            for (int attempt = 0; attempt < 10 && Distance(pairs[a], pairs[b]) < minDistance; attempt++)
            {
                b = random.Next(pairs.Count);
            }

            if (a != b)
            {
                Consider(fit.Solve(start, [a, b], 12));
            }
        }

        int[] inliers = fit.Inliers(best, settings.InlierPixels);
        for (int round = 0; round < 3 && inliers.Length >= 2; round++)
        {
            best = fit.Solve(best, inliers, 30);
            inliers = fit.Inliers(best, settings.InlierPixels);
        }

        if (inliers.Length < settings.MinInliers
            || (inliers.Length < settings.EnoughInliers && inliers.Length < settings.MinInlierRatio * pairs.Count))
        {
            return Failed(
                $"only {inliers.Length} of {pairs.Count} matching points agree on one rotation", pairs.Count, inliers.Length);
        }

        // Last, all pairs near the solution pull together, the closer the stronger. With hundreds of pairs several
        // rotations a quarter of a degree apart each find their hundred pairs within the limit; which one the random
        // pairs hit would change from image to image.
        for (int round = 0; round < 6; round++)
        {
            best = fit.SolveWeighted(best, 3 * settings.InlierPixels, settings.InlierPixels);
        }

        inliers = fit.Inliers(best, settings.InlierPixels);
        double before = fit.Rms(start, inliers);
        double after = fit.Rms(best, inliers);
        if (after > settings.MaxRmsPixels)
        {
            return Failed(
                $"the matching points fit a rotation only to {after:0.0} px: the camera has changed its place or its lens",
                pairs.Count, inliers.Length, before, after);
        }

        CameraModel turned = model.WithRotation(best);
        double centreX = model.FrameWidth / 2, centreY = model.FrameHeight / 2;
        (double X, double Y) moved = fit.Project(turned, model.Direction(centreX, centreY)) ?? (centreX, centreY);
        return new CameraRefit(
            turned, null, pairs.Count, inliers.Length, before, after, Angle(start, best), moved.X - centreX, moved.Y - centreY);

        void Consider(double[] candidate)
        {
            int count = fit.Inliers(candidate, settings.InlierPixels).Length;
            if (count > bestCount)
            {
                (best, bestCount) = (candidate, count);
            }
        }
    }

    private static CameraRefit Failed(string reason, int pairs, int inliers, double before = 0, double after = 0) =>
        new(null, reason, pairs, inliers, before, after, 0, 0, 0);

    private static double Distance(PointPair a, PointPair b) =>
        Math.Sqrt(((a.FromX - b.FromX) * (a.FromX - b.FromX)) + ((a.FromY - b.FromY) * (a.FromY - b.FromY)));

    /// <summary>Angle in degrees between two rotation vectors.</summary>
    private static double Angle(double[] from, double[] to)
    {
        double[] a = CameraModel.RotationMatrix(from[0], from[1], from[2]);
        double[] b = CameraModel.RotationMatrix(to[0], to[1], to[2]);
        double trace = 0;
        for (int i = 0; i < 9; i++)
        {
            trace += a[i] * b[i];
        }

        return Math.Acos(Math.Clamp((trace - 1) / 2, -1, 1)) * 180 / Math.PI;
    }

    /// <summary>The pairs as world directions (old positions) and image points (new positions).</summary>
    private sealed class Fit
    {
        private readonly CameraModel _model;
        private readonly IReadOnlyList<PointPair> _pairs;
        private readonly (double X, double Y, double Z)[] _directions;
        private double[]? _weights; // per index of the fit in progress

        public Fit(CameraModel model, IReadOnlyList<PointPair> pairs)
        {
            _model = model;
            _pairs = pairs;
            _directions = [.. pairs.Select(p => model.Direction(p.FromX, p.FromY))];
        }

        public (double X, double Y)? Project(CameraModel camera, (double X, double Y, double Z) direction)
        {
            double length = Math.Sqrt((direction.X * direction.X) + (direction.Y * direction.Y) + (direction.Z * direction.Z));
            double scale = Far / length;
            return camera.Project(
                camera.Center[0] + (direction.X * scale), camera.Center[1] + (direction.Y * scale), camera.Center[2] + (direction.Z * scale));
        }

        public int[] Inliers(double[] rotation, double limit)
        {
            double[] residuals = Residuals(rotation, null);
            List<int> inliers = [];
            for (int i = 0; i < _pairs.Count; i++)
            {
                if (Math.Sqrt((residuals[2 * i] * residuals[2 * i]) + (residuals[(2 * i) + 1] * residuals[(2 * i) + 1])) <= limit)
                {
                    inliers.Add(i);
                }
            }

            return [.. inliers];
        }

        public double Rms(double[] rotation, int[] indices)
        {
            double[] residuals = Residuals(rotation, indices);
            return Math.Sqrt(residuals.Sum(r => r * r) / indices.Length);
        }

        /// <summary>
        /// One fit over all pairs within <paramref name="reach"/> pixels of the rotation, weighted 1 / (1 + (error / scale)²).
        /// </summary>
        public double[] SolveWeighted(double[] rotation, double reach, double scale)
        {
            double[] residuals = Residuals(rotation, null);
            List<int> near = [];
            List<double> weights = [];
            for (int i = 0; i < _pairs.Count; i++)
            {
                double error = Math.Sqrt((residuals[2 * i] * residuals[2 * i]) + (residuals[(2 * i) + 1] * residuals[(2 * i) + 1]));
                if (error <= reach)
                {
                    near.Add(i);
                    weights.Add(Math.Sqrt(1 / (1 + ((error / scale) * (error / scale)))));
                }
            }

            if (near.Count < 2)
            {
                return rotation;
            }

            _weights = [.. weights];
            try
            {
                return Solve(rotation, [.. near], 30);
            }
            finally
            {
                _weights = null;
            }
        }

        /// <summary>Levenberg-Marquardt over the three components of the rotation vector.</summary>
        public double[] Solve(double[] start, int[] indices, int iterations)
        {
            double[] rotation = [.. start];
            double[] residuals = Residuals(rotation, indices);
            double cost = residuals.Sum(r => r * r);
            double damping = 1e-3;
            const double Step = 1e-6;
            for (int iteration = 0; iteration < iterations; iteration++)
            {
                var jacobian = new double[3][];
                for (int j = 0; j < 3; j++)
                {
                    double[] shifted = [.. rotation];
                    shifted[j] += Step;
                    double[] moved = Residuals(shifted, indices);
                    jacobian[j] = new double[residuals.Length];
                    for (int k = 0; k < residuals.Length; k++)
                    {
                        jacobian[j][k] = (moved[k] - residuals[k]) / Step;
                    }
                }

                var normal = new double[3, 3];
                var gradient = new double[3];
                for (int a = 0; a < 3; a++)
                {
                    for (int k = 0; k < residuals.Length; k++)
                    {
                        gradient[a] += jacobian[a][k] * residuals[k];
                    }

                    for (int b = 0; b < 3; b++)
                    {
                        for (int k = 0; k < residuals.Length; k++)
                        {
                            normal[a, b] += jacobian[a][k] * jacobian[b][k];
                        }
                    }
                }

                for (int a = 0; a < 3; a++)
                {
                    normal[a, a] += (damping * normal[a, a]) + 1e-9;
                }

                if (Solve3(normal, [-gradient[0], -gradient[1], -gradient[2]]) is not { } step)
                {
                    break;
                }

                double[] candidate = [rotation[0] + step[0], rotation[1] + step[1], rotation[2] + step[2]];
                double[] candidateResiduals = Residuals(candidate, indices);
                double candidateCost = candidateResiduals.Sum(r => r * r);
                if (candidateCost < cost)
                {
                    (rotation, residuals, cost) = (candidate, candidateResiduals, candidateCost);
                    damping /= 3;
                    if (Math.Max(Math.Abs(step[0]), Math.Max(Math.Abs(step[1]), Math.Abs(step[2]))) < 1e-10)
                    {
                        break;
                    }
                }
                else
                {
                    damping *= 5;
                }
            }

            return rotation;
        }

        /// <summary>New image position predicted with this rotation minus the one found, x and y per pair.</summary>
        private double[] Residuals(double[] rotation, int[]? indices)
        {
            CameraModel camera = _model.WithRotation(rotation);
            int count = indices?.Length ?? _pairs.Count;
            var residuals = new double[2 * count];
            for (int k = 0; k < count; k++)
            {
                int i = indices?[k] ?? k;
                if (Project(camera, _directions[i]) is { } point)
                {
                    double weight = indices is not null && _weights is not null ? _weights[k] : 1;
                    residuals[2 * k] = (point.X - _pairs[i].ToX) * weight;
                    residuals[(2 * k) + 1] = (point.Y - _pairs[i].ToY) * weight;
                }
                else
                {
                    residuals[2 * k] = Behind;
                    residuals[(2 * k) + 1] = Behind;
                }
            }

            return residuals;
        }

        /// <summary>Solves a 3×3 system by Gaussian elimination with pivoting; null if it is singular.</summary>
        private static double[]? Solve3(double[,] matrix, double[] right)
        {
            for (int column = 0; column < 3; column++)
            {
                int pivot = column;
                for (int row = column + 1; row < 3; row++)
                {
                    if (Math.Abs(matrix[row, column]) > Math.Abs(matrix[pivot, column]))
                    {
                        pivot = row;
                    }
                }

                if (Math.Abs(matrix[pivot, column]) < 1e-300)
                {
                    return null;
                }

                if (pivot != column)
                {
                    for (int k = 0; k < 3; k++)
                    {
                        (matrix[column, k], matrix[pivot, k]) = (matrix[pivot, k], matrix[column, k]);
                    }

                    (right[column], right[pivot]) = (right[pivot], right[column]);
                }

                for (int row = column + 1; row < 3; row++)
                {
                    double factor = matrix[row, column] / matrix[column, column];
                    for (int k = column; k < 3; k++)
                    {
                        matrix[row, k] -= factor * matrix[column, k];
                    }

                    right[row] -= factor * right[column];
                }
            }

            var solution = new double[3];
            for (int row = 2; row >= 0; row--)
            {
                double sum = right[row];
                for (int k = row + 1; k < 3; k++)
                {
                    sum -= matrix[row, k] * solution[k];
                }

                solution[row] = sum / matrix[row, row];
            }

            return solution;
        }
    }
}
