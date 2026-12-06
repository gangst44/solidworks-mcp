using SolidWorks.Interop.sldworks;
using SolidWorksMcp.Core.Com;
using SolidWorksMcp.Core.Model;

namespace SolidWorksMcp.Core.Services;

public sealed partial class DrawingService
{
    // ================================================================== drw_predefined_populate

    public Task<DrwViewsResult> PredefinedPopulateAsync(string? model, string? scale, string? doc, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(model))
            throw SwException.InvalidArgument("'model' must be a saved .sldprt/.sldasm path, handle, or title.");
        double? wantScale = null;
        if (!string.IsNullOrWhiteSpace(scale))
        {
            var (num, den) = DrawingLayout.ParseScale(scale, nameof(scale));
            wantScale = num / den;
        }

        return session.RunAsync("drw_predefined_populate", ctx =>
        {
            var d = ctx.Doc;
            var drw = ctx.Drawing();
            var sheet = drw.DrwCurrentSheet()
                        ?? throw new SwException(ErrorCodes.Internal, "Could not read the current drawing sheet.");
            var (fullPath, _) = ResolveModel(ctx, model);

            var beforeViews = ModelViews(drw, currentSheetOnly: true);
            if (beforeViews.Count == 0)
                throw new SwException(ErrorCodes.InvalidArgument,
                    "The current sheet has no predefined views to populate.",
                    "Open a .drwdot template containing predefined views, or use drw_views_standard to create new views.");

            bool ok = drw.InsertModelInPredefinedView(fullPath);
            if (!ok)
                throw new SwException(ErrorCodes.FeatureFailed,
                    $"InsertModelInPredefinedView failed for '{Path.GetFileName(fullPath)}'.",
                    "Verify the model file exists and the sheet contains empty predefined views.");

            if (wantScale is double s)
                SetSheetScale(drw, sheet, s);

            d.ForceRebuild3(false);
            d.GraphicsRedraw2();

            var afterHits = ModelViews(drw, currentSheetOnly: true);
            var populated = new List<DrwView>();
            int matched = 0;
            foreach (var h in afterHits)
            {
                if (ShowsModel(h.View, fullPath, out _)) matched++;
                populated.Add(ViewInfo(ctx, h.View, true));
            }

            if (matched == 0)
                throw new SwException(ErrorCodes.VerifyFailed,
                    $"No views on sheet '{sheet.GetName()}' show '{Path.GetFileName(fullPath)}' after InsertModelInPredefinedView.",
                    "Check that the template contains predefined views and that the model is saved.");

            var sheetProps = sheet.DrwProps();
            string sheetScale = sheetProps.Length >= 4 && sheetProps[3] > 0
                ? DrawingLayout.FormatScale(sheetProps[2], sheetProps[3])
                : "1:1";

            return new DrwViewsResult
            {
                Doc = ctx.Title(d),
                Model = fullPath,
                Scale = sheetScale,
                Views = populated,
                Checks = [$"populated {matched}/{afterHits.Count} views on '{sheet.GetName()}' with '{Path.GetFileName(fullPath)}', sheet scale {sheetScale}"],
            };
        }, RunOptions.Write(doc) with { Timeout = Longer(session, 90) }, ct);
    }

    // ================================================================== drw_view_move_scale

    public Task<DrwViewResult> ViewMoveScaleAsync(string? view, double[]? centerMm, string? scale, string? doc, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(view))
            throw SwException.InvalidArgument("'view' must name a drawing view (drw_info lists them).");
        if (centerMm is null && string.IsNullOrWhiteSpace(scale))
            throw SwException.InvalidArgument("Provide at least one of 'centerMm' ([x,y] sheet mm) or 'scale' (e.g. \"1:2\" or \"sheet\").");

        double? xM = null, yM = null;
        if (centerMm is not null)
        {
            if (centerMm.Length != 2 || !double.IsFinite(centerMm[0]) || !double.IsFinite(centerMm[1]))
                throw SwException.InvalidArgument("'centerMm' must be [x, y] in sheet mm.");
            xM = centerMm[0] / 1000.0;
            yM = centerMm[1] / 1000.0;
        }

        bool useSheetScale = false;
        double? wantScale = null;
        if (!string.IsNullOrWhiteSpace(scale))
        {
            if (string.Equals(scale.Trim(), "sheet", StringComparison.OrdinalIgnoreCase))
            {
                useSheetScale = true;
            }
            else
            {
                var (num, den) = DrawingLayout.ParseScale(scale, nameof(scale));
                wantScale = num / den;
            }
        }

        return session.RunAsync("drw_view_move_scale", ctx =>
        {
            var d = ctx.Doc;
            var drw = ctx.Drawing();
            var hit = FindView(ctx, drw, view, nameof(view));
            var v = hit.View;
            var checks = new List<string>();

            if (useSheetScale)
            {
                v.UseSheetScale = 1;
                checks.Add("scale set to sheet scale");
            }
            else if (wantScale is double s)
            {
                var curPos = v.DrwPosition();
                double px = xM ?? (curPos.Length >= 2 ? curPos[0] : 0);
                double py = yM ?? (curPos.Length >= 2 ? curPos[1] : 0);
                SetViewScale(v, s, px, py);
                checks.Add($"scale set to {DrawingLayout.FormatScale(s)}");
            }

            if (xM is double nx && yM is double ny)
            {
                v.DrwMoveTo(nx, ny);
                checks.Add($"moved to [{Math.Round(nx * 1000, 2)}, {Math.Round(ny * 1000, 2)}] mm");
            }

            d.EditRebuild3();
            d.GraphicsRedraw2();

            var info = ViewInfo(ctx, v, true);
            return new DrwViewResult
            {
                Doc = ctx.Title(d),
                View = info,
                Checks = checks,
            };
        }, RunOptions.Write(doc), ct);
    }
}
