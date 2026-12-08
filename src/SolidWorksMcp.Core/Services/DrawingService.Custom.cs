using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;
using SolidWorksMcp.Core.Com;
using SolidWorksMcp.Core.Model;
using SolidWorksMcp.Core.Verify;

namespace SolidWorksMcp.Core.Services;

public sealed class DrwDimensionEditResult : ToolResult
{
    public required string View { get; init; }
    public required string Dimension { get; init; }
    public bool Deleted { get; init; }
    public double? ValueMm { get; init; }
    public double[]? TextAtMm { get; init; }
    public string? Prefix { get; init; }
    public string? Suffix { get; init; }
    public string? ArcCondition { get; init; }
    public IReadOnlyList<string>? Checks { get; init; }
}

public sealed record DrwNoteItem(string Name, string Text, double[]? AtMm, bool IsBendNote, double[]? LeaderTipMm = null);

public sealed class DrwNoteListResult : ToolResult
{
    public required string Scope { get; init; }
    public required IReadOnlyList<DrwNoteItem> Notes { get; init; }
}

public sealed class DrwNoteMoveResult : ToolResult
{
    public required string Scope { get; init; }
    public required string Note { get; init; }
    public string? Text { get; init; }
    public bool Deleted { get; init; }
    public double[]? AtMm { get; init; }
    public IReadOnlyList<string>? Checks { get; init; }
}

public sealed class DrwBalloonsArrangeResult : ToolResult
{
    public required string View { get; init; }
    public int Arranged { get; init; }
    public int Swaps { get; init; }
    public int RemainingCrossings { get; init; }
    public int MagneticLines { get; init; }
    public required IReadOnlyList<DrwNoteItem> Balloons { get; init; }
    public IReadOnlyList<string>? Checks { get; init; }
}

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

    public Task<DrwViewResult> ViewMoveScaleAsync(string? view, double[]? centerMm, string? scale, double? angleDeg, bool? visible, string[]? bodies, bool delete, string? doc, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(view))
            throw SwException.InvalidArgument("'view' must name a drawing view (drw_info lists them).");
        if (!delete && centerMm is null && string.IsNullOrWhiteSpace(scale) && angleDeg is null && visible is null && bodies is null)
            throw SwException.InvalidArgument("Provide at least one of 'centerMm' ([x,y] sheet mm), 'scale' (e.g. \"1:2\" or \"sheet\"), 'angleDeg' (e.g. 90), 'visible' (true/false), 'bodies' (body names to isolate), or delete=true.");
        if (angleDeg is double ad && !double.IsFinite(ad))
            throw SwException.InvalidArgument("'angleDeg' must be a finite number in degrees.");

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

            if (delete)
            {
                var beforeInfo = ViewInfo(ctx, v, false);
                d.ClearSelection2(true);
                SelectView(d, hit.Name);
                bool gone = d.Extension.DeleteSelection2((int)(swDeleteSelectionOptions_e.swDelete_Absorbed | swDeleteSelectionOptions_e.swDelete_Children));
                d.ClearSelection2(true);
                if (!gone) DeleteViews(d, [hit.Name]);
                d.EditRebuild3();
                d.GraphicsRedraw2();
                checks.Add($"deleted view '{hit.Name}' (with absorbed detail circles)");
                return new DrwViewResult { Doc = ctx.Title(d), View = beforeInfo, Checks = checks };
            }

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

            if (angleDeg is double deg)
            {
                v.Angle = deg * Math.PI / 180.0;
                checks.Add($"rotated to {Math.Round(deg, 2)} deg");
            }

            if (xM is double nx && yM is double ny)
            {
                v.DrwMoveTo(nx, ny);
                checks.Add($"moved to [{Math.Round(nx * 1000, 2)}, {Math.Round(ny * 1000, 2)}] mm");
            }

            if (visible is bool vis)
            {
                v.SetVisible(vis, true);
                checks.Add(vis ? "view shown (visible=true)" : "view hidden (visible=false)");
            }

            if (bodies is not null)
            {
                if (bodies.Length == 0)
                {
                    v.Bodies = null;
                    checks.Add("cleared body filter (showing all bodies)");
                }
                else
                {
                    var model = ModelOf(hit);
                    if (model is not IPartDoc partDoc)
                        throw SwException.InvalidArgument("'bodies' isolation only applies to multi-body part / weldment views.");
                    var rawBodies = partDoc.GetBodies2((int)swBodyType_e.swSolidBody, false) as object[] ?? [];
                    var allBodies = rawBodies.OfType<IBody2>().ToList();
                    var matched = new List<object>();
                    foreach (var wantName in bodies)
                    {
                        var found = allBodies.FirstOrDefault(b => string.Equals(b.Name, wantName.Trim(), StringComparison.OrdinalIgnoreCase));
                        if (found is null)
                            throw new SwException(ErrorCodes.EntityNotFound,
                                $"No solid body named '{wantName}' in '{Path.GetFileName(model.GetPathName() ?? "")}'.",
                                $"Available bodies: {string.Join(", ", allBodies.Select(b => b.Name).Take(25))}");
                        matched.Add(found);
                    }
                    var wrappers = matched.Select(b => new System.Runtime.InteropServices.DispatchWrapper(b)).ToArray();
                    v.Bodies = wrappers;
                    d.ForceRebuild3(false);
                    checks.Add($"isolated {matched.Count} body(ies) via DispatchWrapper (view reports {Safe(() => v.GetBodiesCount(), -1)} body(ies)): {string.Join(", ", bodies)}");
                }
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

    // ================================================================== drw_dimension_edit

    public Task<DrwDimensionEditResult> DimensionEditAsync(string? view, string? dimension, double[]? textAtMm, string? prefix,
        string? suffix, string? arcCondition, string? arrowSide, bool delete, string? doc, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(view))
            throw SwException.InvalidArgument("'view' must name a drawing view (drw_info lists them).");
        if (string.IsNullOrWhiteSpace(dimension))
            throw SwException.InvalidArgument("'dimension' must name a display dimension, e.g. \"RD6@Drawing View3\" or \"RD6\".");
        if (!delete && textAtMm is null && prefix is null && suffix is null && string.IsNullOrWhiteSpace(arcCondition) && string.IsNullOrWhiteSpace(arrowSide))
            throw SwException.InvalidArgument("Provide at least one of 'textAtMm', 'prefix', 'suffix', 'arcCondition', 'arrowSide', or delete=true.");

        int? wantArcCond = null;
        string? normArcCond = null;
        if (!string.IsNullOrWhiteSpace(arcCondition))
        {
            normArcCond = arcCondition.Trim().ToLowerInvariant();
            wantArcCond = normArcCond switch
            {
                "center" => (int)swArcEndCondition_e.swArcEndConditionCenter,
                "min" => (int)swArcEndCondition_e.swArcEndConditionMin,
                "max" => (int)swArcEndCondition_e.swArcEndConditionMax,
                _ => throw SwException.InvalidArgument($"Unknown arcCondition '{arcCondition}'.", "Use center, min, or max."),
            };
        }

        int? wantArrowSide = null;
        string? normArrowSide = null;
        if (!string.IsNullOrWhiteSpace(arrowSide))
        {
            normArrowSide = arrowSide.Trim().ToLowerInvariant();
            wantArrowSide = normArrowSide switch
            {
                "inside" => (int)swDimensionArrowsSide_e.swDimArrowsInside,
                "outside" => (int)swDimensionArrowsSide_e.swDimArrowsOutside,
                "smart" => (int)swDimensionArrowsSide_e.swDimArrowsSmart,
                "follow_doc" => (int)swDimensionArrowsSide_e.swDimArrowsFollowDoc,
                _ => throw SwException.InvalidArgument($"Unknown arrowSide '{arrowSide}'.", "Use inside, outside, smart, or follow_doc."),
            };
        }

        double? txM = null, tyM = null;
        if (textAtMm is not null)
        {
            if (textAtMm.Length != 2 || !double.IsFinite(textAtMm[0]) || !double.IsFinite(textAtMm[1]))
                throw SwException.InvalidArgument("'textAtMm' must be [x, y] in sheet mm.");
            txM = textAtMm[0] / 1000.0;
            tyM = textAtMm[1] / 1000.0;
        }

        string wantDim = dimension.Trim();

        return session.RunAsync("drw_dimension_edit", ctx =>
        {
            var d = ctx.Doc;
            var drw = ctx.Drawing();
            var hit = FindView(ctx, drw, view, nameof(view));

            IDisplayDimension? match = null;
            string matchedName = "";
            var foundNames = new List<string>();
            foreach (var an in hit.View.DrwAnnotations())
            {
                if (an.GetType() != (int)swAnnotationType_e.swDisplayDimension) continue;
                if ((object?)an.GetSpecificAnnotation() is not IDisplayDimension dd) continue;
                var dim = dd.GetDimension2(0);
                if (dim is null) continue;
                string fullName = dim.FullName ?? "";
                string shortName = FeatureVerifier.ShortName(fullName);
                string baseName = dim.Name ?? "";
                foundNames.Add(shortName);
                if (string.Equals(shortName, wantDim, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(fullName, wantDim, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(baseName, wantDim, StringComparison.OrdinalIgnoreCase))
                {
                    match = dd;
                    matchedName = shortName;
                    break;
                }
            }

            if (match is null)
                throw new SwException(ErrorCodes.EntityNotFound,
                    $"No display dimension named '{wantDim}' in '{hit.Name}'.",
                    foundNames.Count == 0 ? $"'{hit.Name}' has no dimensions." : $"Dimensions in '{hit.Name}': {string.Join(", ", foundNames.Take(20))}.");

            var checks = new List<string>();
            if (delete)
            {
                bool gone = DeleteDimension(d, match);
                if (!gone)
                    throw new SwException(ErrorCodes.FeatureFailed, $"Could not delete dimension '{matchedName}' in '{hit.Name}'.");
                d.EditRebuild3();
                d.GraphicsRedraw2();
                checks.Add($"deleted '{matchedName}'");
                return new DrwDimensionEditResult
                {
                    Doc = ctx.Title(d),
                    View = hit.Name,
                    Dimension = matchedName,
                    Deleted = true,
                    Checks = checks,
                };
            }

            if (prefix is not null)
            {
                match.SetText((int)swDimensionTextParts_e.swDimensionTextPrefix, prefix);
                checks.Add($"prefix set to '{prefix}'");
            }
            if (suffix is not null)
            {
                match.SetText((int)swDimensionTextParts_e.swDimensionTextSuffix, suffix);
                checks.Add($"suffix set to '{suffix}'");
            }
            if (wantArcCond is int ac && match.GetDimension2(0) is IDimension editDim)
            {
                editDim.SetArcEndCondition(1, ac);
                editDim.SetArcEndCondition(2, ac);
                checks.Add($"arcCondition set to '{normArcCond}' (both ends)");
            }
            if (wantArrowSide is int arrSide)
            {
                match.ArrowSide = arrSide;
                checks.Add($"arrowSide set to '{normArrowSide}'");
            }
            double[]? posMm = null;
            var ann = match.DrwAnnotation();
            if (txM is double x && tyM is double y && ann is not null)
            {
                ann.SetPosition2(x, y, 0);
                var p = ann.DrwPosition();
                if (p.Length >= 2)
                    posMm = [Math.Round(p[0] * 1000, 3), Math.Round(p[1] * 1000, 3)];
                checks.Add($"moved text to [{Math.Round(x * 1000, 2)}, {Math.Round(y * 1000, 2)}] mm");
            }

            d.EditRebuild3();
            d.GraphicsRedraw2();

            double? valMm = match.GetDimension2(0) is IDimension readDim ? Math.Round(readDim.SystemValue * 1000, 3) : null;
            return new DrwDimensionEditResult
            {
                Doc = ctx.Title(d),
                View = hit.Name,
                Dimension = matchedName,
                Deleted = false,
                ValueMm = valMm,
                TextAtMm = posMm,
                Prefix = match.GetText((int)swDimensionTextParts_e.swDimensionTextPrefix),
                Suffix = match.GetText((int)swDimensionTextParts_e.swDimensionTextSuffix),
                ArcCondition = normArcCond,
                Checks = checks,
            };
        }, RunOptions.Write(doc), ct);
    }

    // ================================================================== drw_note_list & drw_note_move

    public Task<DrwNoteListResult> NoteListAsync(string? view, string? doc, CancellationToken ct = default) =>
        session.RunAsync("drw_note_list", ctx =>
        {
            var d = ctx.Doc;
            var drw = ctx.Drawing();
            IView targetView;
            string scope;
            if (!string.IsNullOrWhiteSpace(view))
            {
                var hit = FindView(ctx, drw, view, nameof(view));
                targetView = hit.View;
                scope = hit.Name;
            }
            else
            {
                targetView = drw.DrwSheetView() ?? throw new SwException(ErrorCodes.Internal, "Could not read the current sheet view.");
                scope = drw.DrwCurrentSheet()?.GetName() ?? "Sheet";
            }

            var items = new List<DrwNoteItem>();
            foreach (var n in targetView.DrwNotes())
            {
                string name = n.GetName() ?? "";
                string text = (n.GetText() ?? "").Replace("\r\n", "\n");
                var pos = n.DrwAnnotation()?.DrwPosition();
                double[]? atMm = pos is { Length: >= 2 } ? [Math.Round(pos[0] * 1000, 3), Math.Round(pos[1] * 1000, 3)] : null;
                bool isBend = false;
                try { isBend = n.IsBendLineNote; } catch { /* ignore */ }
                double[]? leaderTipMm = null;
                if (TryGetBalloonTipMm(n, n.DrwAnnotation(), out double ltx, out double lty))
                    leaderTipMm = [Math.Round(ltx, 3), Math.Round(lty, 3)];
                items.Add(new DrwNoteItem(name, text, atMm, isBend, leaderTipMm));
            }
            return new DrwNoteListResult { Doc = ctx.Title(d), Scope = scope, Notes = items };
        }, RunOptions.Read(doc), ct);

    public Task<DrwNoteMoveResult> NoteMoveAsync(string? note, double[]? atMm, bool delete, string? view, string? doc, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(note))
            throw SwException.InvalidArgument("'note' must name a drawing note (use drw_note_list to inspect names).");
        if (!delete && atMm is null)
            throw SwException.InvalidArgument("Provide 'atMm' ([x,y] sheet mm) or delete=true.");

        double? xM = null, yM = null;
        if (atMm is not null)
        {
            if (atMm.Length != 2 || !double.IsFinite(atMm[0]) || !double.IsFinite(atMm[1]))
                throw SwException.InvalidArgument("'atMm' must be [x, y] in sheet mm.");
            xM = atMm[0] / 1000.0;
            yM = atMm[1] / 1000.0;
        }

        string want = note.Trim();
        return session.RunAsync("drw_note_move", ctx =>
        {
            var d = ctx.Doc;
            var drw = ctx.Drawing();
            IView targetView;
            string scope;
            if (!string.IsNullOrWhiteSpace(view))
            {
                var hit = FindView(ctx, drw, view, nameof(view));
                targetView = hit.View;
                scope = hit.Name;
            }
            else
            {
                targetView = drw.DrwSheetView() ?? throw new SwException(ErrorCodes.Internal, "Could not read the current sheet view.");
                scope = drw.DrwCurrentSheet()?.GetName() ?? "Sheet";
            }

            INote? match = null;
            var names = new List<string>();
            foreach (var n in targetView.DrwNotes())
            {
                string nm = n.GetName() ?? "";
                names.Add(nm);
                if (string.Equals(nm, want, StringComparison.OrdinalIgnoreCase))
                {
                    match = n;
                    break;
                }
            }
            if (match is null)
                throw new SwException(ErrorCodes.EntityNotFound,
                    $"No note named '{want}' in '{scope}'.",
                    names.Count == 0 ? $"'{scope}' has no notes." : $"Notes in '{scope}': {string.Join(", ", names.Take(20))}.");

            var ann = match.DrwAnnotation() ?? throw new SwException(ErrorCodes.Internal, $"Note '{want}' has no annotation.");
            string text = (match.GetText() ?? "").Replace("\r\n", "\n");
            var checks = new List<string>();

            if (delete)
            {
                d.ClearSelection2(true);
                bool gone = ann.Select2(false, 0) && d.Extension.DeleteSelection2(0);
                d.ClearSelection2(true);
                if (!gone)
                    throw new SwException(ErrorCodes.FeatureFailed, $"Could not delete note '{want}' in '{scope}'.");
                d.GraphicsRedraw2();
                checks.Add($"deleted '{want}'");
                return new DrwNoteMoveResult { Doc = ctx.Title(d), Scope = scope, Note = want, Text = text, Deleted = true, Checks = checks };
            }

            bool moved = ann.SetPosition2(xM!.Value, yM!.Value, 0);
            d.GraphicsRedraw2();
            var pos = ann.DrwPosition();
            double[]? posMm = pos is { Length: >= 2 } ? [Math.Round(pos[0] * 1000, 3), Math.Round(pos[1] * 1000, 3)] : null;
            checks.Add(moved
                ? $"moved '{want}' to [{Math.Round(xM.Value * 1000, 2)}, {Math.Round(yM.Value * 1000, 2)}] mm"
                : $"SetPosition2 returned false for '{want}'");

            return new DrwNoteMoveResult
            {
                Doc = ctx.Title(d),
                Scope = scope,
                Note = want,
                Text = text,
                Deleted = false,
                AtMm = posMm,
                Checks = checks,
            };
        }, RunOptions.Write(doc), ct);
    }

    // ================================================================== drw_balloons_arrange

    public Task<DrwBalloonsArrangeResult> BalloonsArrangeAsync(string? view, double marginMm, double spacingMm, bool magneticLines, string? doc, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(view))
            throw SwException.InvalidArgument("'view' must name a drawing view (drw_info lists them).");
        if (!double.IsFinite(marginMm) || marginMm < 5 || marginMm > 80)
            throw SwException.InvalidArgument($"'marginMm' must be between 5 and 80 (got {marginMm}).");
        if (!double.IsFinite(spacingMm) || spacingMm < 6 || spacingMm > 40)
            throw SwException.InvalidArgument($"'spacingMm' must be between 6 and 40 (got {spacingMm}).");

        return session.RunAsync("drw_balloons_arrange", ctx =>
        {
            var d = ctx.Doc;
            var drw = ctx.Drawing();
            var hit = FindView(ctx, drw, view, nameof(view));
            var sheet = SheetOf(drw, hit);
            var sp = sheet.DrwProps();
            double sheetW = sp.Length >= 6 && sp[5] > 0 ? sp[5] * 1000.0 : 420.0;
            double sheetH = sp.Length >= 7 && sp[6] > 0 ? sp[6] * 1000.0 : 297.0;

            var balloons = new List<(INote Note, IAnnotation Ann, string Name, string Text, double TipX, double TipY)>();
            foreach (var n in hit.View.DrwNotes())
            {
                bool isBal = false;
                try { isBal = n.IsBomBalloon(); } catch { /* ignore */ }
                if (!isBal) continue;
                var ann = n.DrwAnnotation();
                if (ann is null) continue;
                double tx = 0, ty = 0;
                bool hasTip = TryGetBalloonTipMm(n, ann, out tx, out ty);
                if (!hasTip)
                {
                    var pos = ann.DrwPosition();
                    if (pos.Length >= 2) { tx = pos[0] * 1000.0; ty = pos[1] * 1000.0; }
                }
                balloons.Add((n, ann, n.GetName() ?? "", (n.GetText() ?? "").Trim(), tx, ty));
            }
            if (balloons.Count == 0)
                throw SwException.InvalidArgument($"No BOM balloons found in '{hit.Name}'.", "Run drw_annotation_add (kind: 'balloon') first.");

            var geo = GeometryBox(ctx, hit);
            double minX = 28.0, maxX = sheetW - 18.0, minY = 20.0, maxY = sheetH - 18.0;
            bool IsKeepOut(double x, double y) => sheetW > 300 && x >= 198.0 && y <= 78.0;

            double leftX = Math.Max(minX, geo.X0 - marginMm);
            double rightX = Math.Min(maxX, geo.X1 + marginMm);
            double botY = Math.Max(minY, geo.Y0 - marginMm);
            double topY = Math.Min(maxY, geo.Y1 + marginMm);

            // Shortest-path side assignment: assign each balloon to the closest perimeter line (0=Left, 1=Right, 2=Bottom, 3=Top)
            var sideTips = new List<(double X, double Y)>[4];
            for (int s = 0; s < 4; s++) sideTips[s] = [];
            foreach (var b in balloons)
            {
                double dLeft = Math.Abs(b.TipX - leftX);
                double dRight = Math.Abs(rightX - b.TipX);
                // Effective distance to bottom accounts for title-block x-clamp (x <= 194)
                double botClampX = IsKeepOut(b.TipX, botY) ? 194.0 : b.TipX;
                double dBot = Math.Sqrt((b.TipX - botClampX) * (b.TipX - botClampX) + (b.TipY - botY) * (b.TipY - botY));
                double dTop = Math.Abs(topY - b.TipY) + 12.0; // slight preference for Left/Right/Bottom over Top
                int bestSide = 0;
                double bestD = dLeft;
                if (dRight < bestD) { bestD = dRight; bestSide = 1; }
                if (dBot < bestD) { bestD = dBot; bestSide = 2; }
                if (dTop < bestD) { bestSide = 3; }
                sideTips[bestSide].Add((b.TipX, b.TipY));
            }

            // Build compact evenly-spaced slots centered around each side's actual balloon tips (avoiding long diagonal leaders)
            var slots = new List<(double X, double Y, int Side, int SideIdx, int SideCount)>(balloons.Count);
            void AddVerticalSlots(int side, double x, List<(double X, double Y)> tips)
            {
                int count = tips.Count;
                if (count <= 0) return;
                double tMin = tips.Min(p => p.Y), tMax = tips.Max(p => p.Y);
                double needSpan = spacingMm * Math.Max(0, count - 1);
                double span = Math.Max(needSpan, Math.Min(tMax - tMin + 8.0, Math.Max(needSpan, (geo.Y1 - geo.Y0) * 0.85)));
                double mid = (tMin + tMax) / 2.0;
                double lo = Math.Max(minY, mid - span / 2.0);
                double hi = Math.Min(maxY, lo + span);
                if (hi - lo < needSpan) lo = Math.Max(minY, hi - needSpan);
                if (IsKeepOut(x, lo))
                {
                    lo = 84.0;
                    hi = Math.Min(maxY, Math.Max(hi, lo + needSpan));
                }
                for (int i = 0; i < count; i++)
                {
                    double y = count == 1 ? Math.Clamp(mid, lo, hi) : hi - i * (hi - lo) / (count - 1);
                    slots.Add((x, y, side, i, count));
                }
            }
            void AddHorizontalSlots(int side, double y, List<(double X, double Y)> tips)
            {
                int count = tips.Count;
                if (count <= 0) return;
                double tMin = tips.Min(p => p.X), tMax = tips.Max(p => p.X);
                double needSpan = spacingMm * Math.Max(0, count - 1);
                double xLimitHi = IsKeepOut(maxX, y) ? 194.0 : maxX;
                double span = Math.Max(needSpan, Math.Min(tMax - tMin + 8.0, xLimitHi - minX));
                double mid = (tMin + tMax) / 2.0;
                double hi = Math.Min(xLimitHi, mid + span / 2.0);
                double lo = Math.Max(minX, hi - span);
                if (hi - lo < needSpan) hi = Math.Min(xLimitHi, lo + needSpan);
                for (int i = 0; i < count; i++)
                {
                    double x = count == 1 ? Math.Clamp(mid, lo, hi) : lo + i * (hi - lo) / (count - 1);
                    slots.Add((x, y, side, i, count));
                }
            }

            AddVerticalSlots(0, leftX, sideTips[0]);
            AddVerticalSlots(1, rightX, sideTips[1]);
            AddHorizontalSlots(2, botY, sideTips[2]);
            AddHorizontalSlots(3, topY, sideTips[3]);

            int nBal = balloons.Count;
            var assign = Enumerable.Range(0, nBal).ToArray();

            static double Dist(double x1, double y1, double x2, double y2) => Math.Sqrt((x2 - x1) * (x2 - x1) + (y2 - y1) * (y2 - y1));
            static double Cross2(double ax, double ay, double bx, double by, double cx2, double cy2) => (bx - ax) * (cy2 - ay) - (by - ay) * (cx2 - ax);
            static bool SegmentsIntersect(double ax, double ay, double bx, double by, double cx2, double cy2, double dx2, double dy2)
            {
                double d1 = Cross2(cx2, cy2, dx2, dy2, ax, ay);
                double d2 = Cross2(cx2, cy2, dx2, dy2, bx, by);
                double d3 = Cross2(ax, ay, bx, by, cx2, cy2);
                double d4 = Cross2(ax, ay, bx, by, dx2, dy2);
                return ((d1 > 1e-6 && d2 < -1e-6) || (d1 < -1e-6 && d2 > 1e-6)) &&
                       ((d3 > 1e-6 && d4 < -1e-6) || (d3 < -1e-6 && d4 > 1e-6));
            }

            int totalSwaps = 0;
            for (int iter = 0; iter < 500; iter++)
            {
                bool changed = false;
                for (int i = 0; i < nBal; i++)
                {
                    for (int j = i + 1; j < nBal; j++)
                    {
                        var si = slots[assign[i]];
                        var sj = slots[assign[j]];
                        double cur = Dist(balloons[i].TipX, balloons[i].TipY, si.X, si.Y) + Dist(balloons[j].TipX, balloons[j].TipY, sj.X, sj.Y);
                        double swp = Dist(balloons[i].TipX, balloons[i].TipY, sj.X, sj.Y) + Dist(balloons[j].TipX, balloons[j].TipY, si.X, si.Y);
                        bool cross = SegmentsIntersect(balloons[i].TipX, balloons[i].TipY, si.X, si.Y, balloons[j].TipX, balloons[j].TipY, sj.X, sj.Y);
                        if (cross || swp < cur - 1e-3)
                        {
                            (assign[i], assign[j]) = (assign[j], assign[i]);
                            totalSwaps++;
                            changed = true;
                        }
                    }
                }
                if (!changed) break;
            }

            int remainingCross = 0;
            for (int i = 0; i < nBal; i++)
                for (int j = i + 1; j < nBal; j++)
                    if (SegmentsIntersect(balloons[i].TipX, balloons[i].TipY, slots[assign[i]].X, slots[assign[i]].Y,
                                          balloons[j].TipX, balloons[j].TipY, slots[assign[j]].X, slots[assign[j]].Y))
                        remainingCross++;

            var resultItems = new List<DrwNoteItem>(nBal);
            var sideGroups = new List<(INote Note, double X, double Y, int Idx)>[4];
            for (int s = 0; s < 4; s++) sideGroups[s] = [];

            for (int i = 0; i < nBal; i++)
            {
                var slot = slots[assign[i]];
                balloons[i].Ann.SetPosition2(slot.X / 1000.0, slot.Y / 1000.0, 0);
                sideGroups[slot.Side].Add((balloons[i].Note, slot.X, slot.Y, slot.SideIdx));
                resultItems.Add(new DrwNoteItem(
                    balloons[i].Name,
                    balloons[i].Text,
                    [Math.Round(slot.X, 2), Math.Round(slot.Y, 2)],
                    false,
                    [Math.Round(balloons[i].TipX, 2), Math.Round(balloons[i].TipY, 2)]));
            }

            // Optionally insert native SOLIDWORKS Magnetic Lines along each side with >= 2 balloons and snap balloons onto them
            int magCreated = 0;
            if (magneticLines && (object?)ctx.App.GetMathUtility() is IMathUtility math)
            {
                for (int s = 0; s < 4; s++)
                {
                    var grp = sideGroups[s];
                    if (grp.Count < 2) continue;
                    grp.Sort((a, b) => a.Idx.CompareTo(b.Idx));
                    var first = grp[0];
                    var last = grp[^1];
                    try
                    {
                        var mp0 = (MathPoint)(object)math.CreatePoint(new double[] { first.X / 1000.0, first.Y / 1000.0, 0.0 });
                        var mp1 = (MathPoint)(object)math.CreatePoint(new double[] { last.X / 1000.0, last.Y / 1000.0, 0.0 });
                        var ml = sheet.InsertMagneticLine(mp0, mp1);
                        if (ml is not null)
                        {
                            double lineLenM = Math.Sqrt(
                                (last.X - first.X) * (last.X - first.X) +
                                (last.Y - first.Y) * (last.Y - first.Y)) / 1000.0;
                            ml.EqualSpacing = true;
                            for (int k = 0; k < grp.Count; k++)
                            {
                                double locM = grp.Count == 1 ? lineLenM * 0.5 : (double)k / (grp.Count - 1) * lineLenM;
                                try { ml.AddNote((Note)grp[k].Note, locM); } catch { /* ignore */ }
                            }
                            magCreated++;
                        }
                    }
                    catch { /* ignore */ }
                }
            }

            d.GraphicsRedraw2();

            return new DrwBalloonsArrangeResult
            {
                Doc = ctx.Title(d),
                View = hit.Name,
                Arranged = nBal,
                Swaps = totalSwaps,
                RemainingCrossings = remainingCross,
                MagneticLines = magCreated,
                Balloons = resultItems,
                Checks = [$"arranged {nBal} BOM balloon(s) around '{hit.Name}' ({totalSwaps} 2-opt swap(s), {remainingCross} crossing(s), {magCreated} magnetic line(s))"],
            };
        }, RunOptions.Write(doc), ct);
    }

    /// <summary>Returns the true arrowhead attachment point [x, y] in sheet mm for a note/balloon with a leader.</summary>
    private static bool TryGetBalloonTipMm(INote n, IAnnotation? ann, out double txMm, out double tyMm)
    {
        txMm = 0;
        tyMm = 0;
        double bx = 0, by = 0;
        bool hasBalPos = false;
        if (ann?.DrwPosition() is { Length: >= 2 } bp)
        {
            bx = bp[0] * 1000.0;
            by = bp[1] * 1000.0;
            hasBalPos = true;
        }
        // 1) IAnnotation.GetLeaderPointsAtIndex(0) returns full leader polyline [x0,y0,z0, ..., xn,yn,zn];
        //    the endpoint furthest from the balloon circle center is guaranteed to be the arrowhead attachment point.
        if (ann is not null)
        {
            try
            {
                if (ann.GetLeaderCount() > 0 && ComArgs.Doubles((object?)ann.GetLeaderPointsAtIndex(0)) is { Length: >= 6 } pts)
                {
                    double x0 = pts[0] * 1000.0, y0 = pts[1] * 1000.0;
                    double xn = pts[^3] * 1000.0, yn = pts[^2] * 1000.0;
                    if (!hasBalPos)
                    {
                        txMm = xn; tyMm = yn;
                        return true;
                    }
                    double d0 = (x0 - bx) * (x0 - bx) + (y0 - by) * (y0 - by);
                    double dn = (xn - bx) * (xn - bx) + (yn - by) * (yn - by);
                    if (dn >= d0) { txMm = xn; tyMm = yn; }
                    else { txMm = x0; tyMm = y0; }
                    return true;
                }
            }
            catch { /* ignore */ }
        }
        // 2) Fallback: INote.GetAttachPos()
        try
        {
            if (ComArgs.Doubles((object?)n.GetAttachPos()) is { Length: >= 2 } ap)
            {
                txMm = ap[0] * 1000.0;
                tyMm = ap[1] * 1000.0;
                return true;
            }
        }
        catch { /* ignore */ }
        return false;
    }
}
