using System.ComponentModel;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using SolidWorksMcp.Core;
using SolidWorksMcp.Core.Model;
using SolidWorksMcp.Core.Services;
using SolidWorksMcp.Server.Hosting;

namespace SolidWorksMcp.Server.Tools;

/// <summary>
/// Drawings (DESIGN §4.10): sheet setup, standard / projected / section / detail views, model and manual dimensions, notes,
/// BOM tables, center marks and a read-only overview. Sheet positions are mm from the sheet's lower-left corner; model
/// references (drw_dimension_add) are in the view's model, in model mm.
/// </summary>
[McpServerToolType, Toolset("drawing")]
public sealed class DrawingTools(SwSession session)
{
    private const string DocDesc = "Drawing (handle, title or path); default: the target document.";
    private const string ParentDesc = "Parent view name, e.g. \"Drawing View1\" (drw_info lists views).";
    private const string LabelDesc = "View label letter; default: the next free one.";
    private const string AtDesc = "Center of the new view [x,y] sheet mm; default: free space beside the parent.";

    private readonly DrawingService _svc = new(session);

    [McpServerTool(Name = "drw_sheet_setup", Title = "Drawing sheet setup", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Sheet size / paper, orientation, scale, projection (first or third angle) and sheet format (title block) of the current " +
                 "sheet, or of 'sheet' (it becomes current); omitted settings stay. Verified by reading the sheet back (a mismatch restores " +
                 "the previous setup).")]
    public async Task<string> DrwSheetSetup(
        [Description("a4 | a3 | a2 | a1 | a0 | a | b | c | d | e | user")] string? size = null,
        [Description("landscape | portrait")] string? orientation = null,
        [Description("Size user: width in mm.")] double? widthMm = null,
        [Description("Size user: height in mm.")] double? heightMm = null,
        [Description("Sheet scale, e.g. \"1:2\".")] string? scale = null,
        [Description("first_angle | third_angle; default with a new format: iso first, ansi third.")] string? projection = null,
        [Description("iso | ansi | none | path of a .slddrt sheet format.")] string? format = null,
        [Description("The sheet to set up and make current (drw_info lists them); default: the current sheet.")] string? sheet = null,
        [Description(DocDesc)] string? doc = null,
        CancellationToken cancellationToken = default) =>
        ResultJson.Serialize(await _svc.SheetSetupAsync(new DrwSheetRequest
        {
            Doc = doc, Size = size, Orientation = orientation, WidthMm = widthMm, HeightMm = heightMm, Scale = scale,
            Projection = projection, Format = format, Sheet = sheet,
        }, cancellationToken));

    [McpServerTool(Name = "drw_sheet_add", Title = "Add drawing sheet", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false)]
    [Description("Adds a sheet to the drawing and makes it current (later views and tables go on it); size, scale, projection and format " +
                 "default to the current sheet's. Verified: the sheet count, the new sheet current, and its setup read back; else removed.")]
    public async Task<string> DrwSheetAdd(
        [Description("Sheet name (default Sheet2, Sheet3, ...).")] string? name = null,
        [Description("a4 | a3 | a2 | a1 | a0 | a | b | c | d | e | user")] string? size = null,
        [Description("landscape | portrait")] string? orientation = null,
        [Description("Size user: width in mm.")] double? widthMm = null,
        [Description("Size user: height in mm.")] double? heightMm = null,
        [Description("Sheet scale, e.g. \"1:2\".")] string? scale = null,
        [Description("first_angle | third_angle")] string? projection = null,
        [Description("iso | ansi | none | path of a .slddrt sheet format.")] string? format = null,
        [Description(DocDesc)] string? doc = null,
        CancellationToken cancellationToken = default) =>
        ResultJson.Serialize(await _svc.SheetAddAsync(new DrwSheetAddRequest
        {
            Doc = doc, Name = name, Size = size, Orientation = orientation, WidthMm = widthMm, HeightMm = heightMm, Scale = scale,
            Projection = projection, Format = format,
        }, cancellationToken));

    [McpServerTool(Name = "drw_view_add", Title = "Flat-pattern or auxiliary view", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false)]
    [Description("Adds a flat-pattern view of a saved sheet-metal part (the blank, with bend lines) or an auxiliary view looking square " +
                 "onto an angled edge of a parent view. Verified: the view's type and model, the auxiliary direction square to the " +
                 "edge, overlaps; else removed.")]
    public async Task<string> DrwViewAdd(
        [Description("flat_pattern | auxiliary")] string kind,
        [Description("flat_pattern: the saved sheet-metal part (path, handle or title).")] string? model = null,
        [Description("auxiliary: the parent view (drw_info).")] string? parent = null,
        [Description("auxiliary: a straight edge of the parent's model to look square at, e.g. {type:'edge', at:[x,y,z]} (model mm).")] EntityRef? edge = null,
        [Description("The view's centre [x,y] sheet mm; default: a free spot (beside the parent for auxiliary).")] double[]? atMm = null,
        [Description("flat_pattern: view scale, e.g. \"1:2\" (default: the sheet's).")] string? scale = null,
        [Description("flat_pattern: show bend lines.")] bool bendLines = true,
        [Description("auxiliary: view label, e.g. \"B\".")] string? label = null,
        [Description(DocDesc)] string? doc = null,
        CancellationToken cancellationToken = default) =>
        ResultJson.Serialize(await _svc.ViewAddAsync(new DrwViewAddRequest
        {
            Doc = doc, Kind = kind, Model = model, Parent = parent, Edge = edge, AtMm = atMm, Scale = scale, BendLines = bendLines, Label = label,
        }, cancellationToken));

    [McpServerTool(Name = "drw_view_edit", Title = "Break view / broken-out section", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false)]
    [Description("Edits a view: break (shortens a long part between two break lines, sheet mm) or broken_out (cuts a circular window " +
                 "depthMm into the model to show inside). Verified: break lines and a shorter outline, or one more broken-out section; " +
                 "else undone.")]
    public async Task<string> DrwViewEdit(
        [Description("break | broken_out")] string kind,
        [Description("The view (drw_info).")] string view,
        [Description("break: vertical (lines across a horizontal part, positions on sheet x) | horizontal (positions on sheet y).")] string? lines = null,
        [Description("break: first break line, sheet mm.")] double? fromMm = null,
        [Description("break: second break line, sheet mm.")] double? toMm = null,
        [Description("break: zigzag | straight | small_zigzag | curve | jagged")] string? style = null,
        [Description("broken_out: the cut's centre [x,y] sheet mm.")] double[]? centerMm = null,
        [Description("broken_out: the cut's radius, sheet mm.")] double? radiusMm = null,
        [Description("broken_out: cut depth, model mm from the front.")] double? depthMm = null,
        [Description(DocDesc)] string? doc = null,
        CancellationToken cancellationToken = default) =>
        ResultJson.Serialize(await _svc.ViewEditAsync(new DrwViewEditRequest
        {
            Doc = doc, Kind = kind, View = view, Lines = lines, FromMm = fromMm, ToMm = toMm, Style = style, CenterMm = centerMm,
            RadiusMm = radiusMm, DepthMm = depthMm,
        }, cancellationToken));

    [McpServerTool(Name = "drw_views_standard", Title = "Standard drawing views", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false)]
    [Description("Standard / orthographic views (front, top, right, iso, ...) of a saved part or assembly, laid out for the sheet's " +
                 "projection without overlaps and scaled to fit unless scale is given. Verified per view: model, orientation and scale read " +
                 "back. Returns each view's name, centerMm, boundsMm (outline) and modelBoxMm (the model box on the sheet).")]
    public Task<string> DrwViewsStandard(
        IProgress<ProgressNotificationValue> progress,
        [Description("Saved .sldprt/.sldasm path, or an open saved document (handle or title).")] string model,
        [Description("front | top | right | iso | back | bottom | left; default [front, top, right, iso].")] string[]? views = null,
        [Description("View scale, e.g. \"1:2\"; default: the sheet scale if it fits, else a standard scale that does.")] string? scale = null,
        [Description(DocDesc)] string? doc = null,
        CancellationToken cancellationToken = default) =>
        Output.Json(_svc.ViewsStandardAsync(model, views, scale, doc, cancellationToken), progress, "drw_views_standard");

    [McpServerTool(Name = "drw_view_projected", Title = "Projected view", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false)]
    [Description("Projected view of a parent view on one side of it (left/right/up/down), or a diagonal projected isometric view " +
                 "(iso / iso_br / iso_tr / iso_tl / iso_bl) that inherits the parent view's upright orientation. Verified; otherwise removed.")]
    public Task<string> DrwViewProjected(
        IProgress<ProgressNotificationValue> progress,
        [Description(ParentDesc)] string parent,
        [Description("left | right | up | down | iso | iso_br | iso_tr | iso_tl | iso_bl")] string direction,
        [Description(DocDesc)] string? doc = null,
        CancellationToken cancellationToken = default) =>
        Output.Json(_svc.ProjectedAsync(parent, direction, doc, cancellationToken), progress, "drw_view_projected");

    [McpServerTool(Name = "drw_view_section", Title = "Section view", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false)]
    [Description("Section view (A-A) along a straight cut line across the parent view, in sheet mm; the line must cross the whole part " +
                 "(see modelBoxMm in drw_info). Verified: a section view looking along the cutting-plane normal, showing the cut extents; " +
                 "otherwise removed.")]
    public Task<string> DrwViewSection(
        IProgress<ProgressNotificationValue> progress,
        [Description(ParentDesc)] string parent,
        [Description("Cut line start [x,y] sheet mm, outside the part.")] double[] lineStartMm,
        [Description("Cut line end [x,y] sheet mm, outside the part.")] double[] lineEndMm,
        [Description(LabelDesc)] string? label = null,
        [Description(AtDesc)] double[]? atMm = null,
        [Description(DocDesc)] string? doc = null,
        CancellationToken cancellationToken = default) =>
        Output.Json(_svc.SectionAsync(parent, lineStartMm, lineEndMm, label, atMm, doc, cancellationToken), progress, "drw_view_section");

    [McpServerTool(Name = "drw_view_detail", Title = "Detail view", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false)]
    [Description("Detail view: an enlarged circular region of the parent view (center and radius in sheet mm). Verified: a detail view at " +
                 "the scale, otherwise removed; warns when it shows no edges (detail views looked empty in earlier tests: check a PDF).")]
    public Task<string> DrwViewDetail(
        IProgress<ProgressNotificationValue> progress,
        [Description(ParentDesc)] string parent,
        [Description("Circle center [x,y] sheet mm, on the part.")] double[] centerMm,
        [Description("Circle radius in sheet mm.")] double radiusMm,
        [Description("Detail scale, e.g. \"2:1\"; default: twice the parent's.")] string? scale = null,
        [Description(LabelDesc)] string? label = null,
        [Description(AtDesc)] double[]? atMm = null,
        [Description(DocDesc)] string? doc = null,
        CancellationToken cancellationToken = default) =>
        Output.Json(_svc.DetailAsync(parent, centerMm, radiusMm, scale, label, atMm, doc, cancellationToken), progress, "drw_view_detail");

    [McpServerTool(Name = "drw_dimensions_auto", Title = "Insert model dimensions", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false)]
    [Description("Model items / auto dimensions: inserts the model's sketch and feature dimensions (marked for drawing) into the views. " +
                 "Returns the dimensions added per view, counted before and after; none comes with a hint why.")]
    public Task<string> DrwDimensionsAuto(
        IProgress<ProgressNotificationValue> progress,
        [Description("View names; default: every view.")] string[]? views = null,
        [Description(DocDesc)] string? doc = null,
        CancellationToken cancellationToken = default) =>
        Output.Json(_svc.DimensionsAutoAsync(views, doc, cancellationToken), progress, "drw_dimensions_auto");

    [McpServerTool(Name = "drw_dimension_add", Title = "Drawing dimension", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false)]
    [Description("Dimension edges or vertices of the view's model in a drawing view (a reference dimension): linear, horizontal, vertical, " +
                 "radial, diameter, angular, or a hole callout (Hole Wizard holes: size, depth, thread). References are in model mm, e.g. " +
                 "a:{type:'edge',at:[0,30,20]}. Verified: the value SOLIDWORKS reads equals the geometry, otherwise removed. Tolerances: " +
                 "dimension_tolerance_set with the returned name.")]
    public async Task<string> DrwDimensionAdd(
        [Description("View name (drw_info lists views).")] string view,
        [Description("Edge, vertex, sketch_segment, or revolved/conical face (resolves to visible silhouette edge, e.g. turned chamfers).")] EntityRef a,
        [Description("Second edge, vertex, sketch_segment, or revolved face (distance, angle, or chamfer reference).")] EntityRef? b = null,
        [Description("linear | horizontal | vertical | radial | diameter | angular | hole_callout | chamfer (a=chamfer edge, b=reference edge)")] string kind = "linear",
        [Description("Dimension text [x,y] sheet mm; default: beside the view.")] double[]? textAtMm = null,
        [Description(DocDesc)] string? doc = null,
        CancellationToken cancellationToken = default) =>
        ResultJson.Serialize(await _svc.DimensionAddAsync(view, a, b, kind, textAtMm, doc, cancellationToken));

    [McpServerTool(Name = "drw_ordinate_add", Title = "Ordinate dimension chain", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false)]
    [Description("Insert a horizontal or vertical ordinate dimension chain in a drawing view from a shared datum edge/vertex/sketch_segment (0) " +
                 "to one or more target edges, vertices, circular hole centers, or flat-pattern bend lines. Much cleaner than stacked baseline dimensions " +
                 "when 3+ features share the same datum edge.")]
    public async Task<string> DrwOrdinateAdd(
        [Description("View name (drw_info lists views).")] string view,
        [Description("horizontal (X distances, placed at Y=lineCoordMm) | vertical (Y distances, placed at X=lineCoordMm)")] string direction,
        [Description("Datum edge, vertex, or sketch_segment that becomes 0.")] EntityRef origin,
        [Description("One or more target edges, vertices, circular hole edges, or sketch_segments to measure from origin.")] EntityRef[] targets,
        [Description("Sheet coordinate (mm) for the aligned ordinate text: Y for horizontal ordinates, X for vertical ordinates.")] double lineCoordMm,
        [Description(DocDesc)] string? doc = null,
        CancellationToken cancellationToken = default) =>
        ResultJson.Serialize(await _svc.OrdinateAddAsync(view, direction, origin, targets, lineCoordMm, doc, cancellationToken));

    [McpServerTool(Name = "drw_note_add", Title = "Drawing note", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false)]
    [Description("Note / text on the sheet, or in a view (it then moves with the view), at [x,y] sheet mm; \\n starts a new line. " +
                 "Verified: text and position read back.")]
    public async Task<string> DrwNoteAdd(
        [Description("Note text.")] string text,
        [Description("Position [x,y] sheet mm, from the lower-left corner.")] double[] atMm,
        [Description("Text height in mm.")] double? heightMm = null,
        [Description("View to attach the note to; default: the sheet.")] string? view = null,
        [Description(DocDesc)] string? doc = null,
        CancellationToken cancellationToken = default) =>
        ResultJson.Serialize(await _svc.NoteAddAsync(text, atMm, heightMm, view, doc, cancellationToken));

    [McpServerTool(Name = "drw_annotation_add", Title = "Drawing annotation", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false)]
    [Description("GD&T and symbols in a view, on an edge of the view's model (model mm): datum feature (label), surface finish " +
                 "(roughness Ra), geometric tolerance frame (characteristic, tolerance, Ø, MMC/LMC, datums), ISO weld symbol (type, size, " +
                 "length, side, all around, field) or a BOM balloon (without 'at': every component). Verified: what it reads back and the " +
                 "attachment; otherwise removed.")]
    public async Task<string> DrwAnnotationAdd(
        [Description("datum | surface_finish | gtol | weld | balloon")] string kind,
        [Description("View name (drw_info lists views).")] string view,
        [Description("Edge or vertex it points to (model mm), e.g. {type:'edge',at:[0,20,10]}; gtol, balloon: optional.")] EntityRef? at = null,
        [Description("Symbol position [x,y] sheet mm; default: beside the edge, outside the view.")] double[]? atMm = null,
        [Description("datum: the letter, e.g. A (default).")] string? label = null,
        [Description("surface_finish: roughness Ra in µm, e.g. \"1.6\".")] string? roughness = null,
        [Description("surface_finish: basic (default) | machining_required | no_machining")] string? finish = null,
        [Description("gtol: flatness, straightness, circularity, cylindricity, line_profile, surface_profile, parallelism, perpendicularity, angularity, position, concentricity, symmetry, circular_runout, total_runout")] string? characteristic = null,
        [Description("gtol: tolerance in mm, e.g. \"0.05\".")] string? tolerance = null,
        [Description("gtol: a diameter (Ø) tolerance zone.")] bool diameter = false,
        [Description("gtol: none (default) | mmc | lmc")] string? material = null,
        [Description("gtol: datum letters, e.g. [\"A\",\"B\"].")] string[]? datums = null,
        [Description("weld: fillet (default) | square | v | bevel | u | j | butt | backing | plug | spot | seam")] string? weld = null,
        [Description("weld: text left of the symbol, e.g. \"a5\" (throat).")] string? size = null,
        [Description("weld: text right of the symbol, e.g. \"50\" (length).")] string? length = null,
        [Description("weld: arrow (default) | other | both")] string? side = null,
        [Description("weld: weld all around.")] bool allAround = false,
        [Description("weld: a field (site) weld.")] bool field = false,
        [Description(DocDesc)] string? doc = null,
        CancellationToken cancellationToken = default) =>
        ResultJson.Serialize(await _svc.AnnotationAddAsync(new DrwAnnotationRequest
        {
            Doc = doc, Kind = kind, View = view, At = at, AtMm = atMm, Label = label, Roughness = roughness, Finish = finish,
            Characteristic = characteristic, Tolerance = tolerance, Diameter = diameter, Material = material, Datums = datums,
            Weld = weld, Size = size, Length = length, Side = side, AllAround = allAround, Field = field,
        }, cancellationToken));

    [McpServerTool(Name = "drw_table_add", Title = "Hole, revision or cut-list table", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false)]
    [Description("Hole table for a view of a part (tag, X/Y from a datum origin vertex, size of each hole through a face), a weldment " +
                 "cut-list table for a view of a weldment (members, lengths, quantities), or a revision table with new rows (A, B, …). " +
                 "Verified: every hole's row, one row per cut-list item, or every revision read back; otherwise removed.")]
    public Task<string> DrwTableAdd(
        IProgress<ProgressNotificationValue> progress,
        [Description("hole | revision | cut_list")] string kind,
        [Description("hole, cut_list: the view (drw_info lists views).")] string? view = null,
        [Description("hole: datum origin vertex (model mm), e.g. {type:'vertex',at:[-50,-30,20]}; default: the face's lowest-left vertex.")] EntityRef? origin = null,
        [Description("hole: planar face the holes go through; default: the face toward the viewer with the most holes.")] EntityRef? face = null,
        [Description("revision: one description per new revision, e.g. [\"First release\"].")] string[]? revisions = null,
        [Description("Table corner [x,y] sheet mm (hole: top-left, default below the view; revision, cut_list: top-right, default the sheet's).")] double[]? atMm = null,
        [Description("Template (.sldholtbt / .sldrevtbt / .sldwldtbt); default: SOLIDWORKS' standard one.")] string? template = null,
        [Description("cut_list only: optional item number (e.g. \"7\") to keep visible while hiding all other rows (for single-body weldment/sheet-metal detail sheets).")] string? itemNo = null,
        [Description(DocDesc)] string? doc = null,
        CancellationToken cancellationToken = default) =>
        Output.Json(_svc.TableAddAsync(new DrwTableRequest
        {
            Doc = doc, Kind = kind, View = view, Origin = origin, Face = face, Revisions = revisions, AtMm = atMm, Template = template, ItemNo = itemNo,
        }, cancellationToken), progress, "drw_table_add");

    [McpServerTool(Name = "drw_table_delete", Title = "Delete drawing tables on a sheet", ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = false)]
    [Description("Deletes drawing tables (cut_list, bom, hole, revision, or all) from the specified sheet (or current sheet).")]
    public Task<string> DrwTableDelete(
        IProgress<ProgressNotificationValue> progress,
        [Description("Sheet name (drw_info lists sheets); default: current sheet.")] string? sheet = null,
        [Description("Table kind filter: all | cut_list | bom | hole | revision (default: all).")] string? kind = null,
        [Description(DocDesc)] string? doc = null,
        CancellationToken cancellationToken = default) =>
        Output.Json(_svc.TableDeleteAsync(sheet, kind, doc, cancellationToken), progress, "drw_table_delete");

    [McpServerTool(Name = "drw_bom_add", Title = "Bill of materials", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false)]
    [Description("BOM / bill of materials table (top level) for the model shown in a view. When atMm is omitted, snaps automatically to the sheet format's BOM anchor point (e.g. title block header). Returns the rows and columns read back from the table.")]
    public Task<string> DrwBomAdd(
        IProgress<ProgressNotificationValue> progress,
        [Description("View whose model is listed.")] string view,
        [Description("Optional manual top-right corner [x,y] sheet mm; omit to snap automatically to the sheet format's BOM anchor point.")] double[]? atMm = null,
        [Description("BOM template (.sldbomtbt); default: bom-standard.")] string? template = null,
        [Description(DocDesc)] string? doc = null,
        CancellationToken cancellationToken = default) =>
        Output.Json(_svc.BomAddAsync(view, atMm, template, doc, cancellationToken), progress, "drw_bom_add");

    [McpServerTool(Name = "drw_center_marks", Title = "Center marks", ReadOnly = false, Destructive = true, Idempotent = false, OpenWorld = false)]
    [Description("Adds center marks on holes seen face-on in drawing views, or deletes all center marks in the specified view(s) when delete=true.")]
    public Task<string> DrwCenterMarks(
        IProgress<ProgressNotificationValue> progress,
        [Description("View names; default: the views of the current sheet.")] string[]? views = null,
        [Description("Delete all center marks in the specified view(s) when true (e.g. to clear stray auto-inserted pattern centermarks).")] bool delete = false,
        [Description(DocDesc)] string? doc = null,
        CancellationToken cancellationToken = default) =>
        Output.Json(_svc.CenterMarksAsync(views, delete, doc, cancellationToken), progress, "drw_center_marks");

    [McpServerTool(Name = "drw_info", Title = "Drawing info", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Drawing overview: sheets (size, scale, projection, format) and their views (name, type, orientation, scale, centerMm, " +
                 "boundsMm, modelBoxMm, model, configuration, parent) with annotation counts (dimensions, notes, tables, center marks). " +
                 "Positions are sheet mm from the lower-left corner.")]
    public async Task<string> DrwInfo(
        [Description(DocDesc)] string? doc = null,
        CancellationToken cancellationToken = default) =>
        ResultJson.Serialize(await _svc.InfoAsync(doc, cancellationToken));

    [McpServerTool(Name = "drw_predefined_populate", Title = "Populate predefined views", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false)]
    [Description("Populates all predefined views on the current sheet (from a .drwdot template) with a saved .sldprt/.sldasm model via " +
                 "InsertModelInPredefinedView, optionally setting the sheet scale. Rebuilds and returns every view's updated centerMm, boundsMm, " +
                 "modelBoxMm and scale.")]
    public Task<string> DrwPredefinedPopulate(
        IProgress<ProgressNotificationValue> progress,
        [Description("Saved .sldprt/.sldasm path, or an open saved document (handle or title).")] string model,
        [Description("Optional sheet scale to apply, e.g. \"1:2\".")] string? scale = null,
        [Description(DocDesc)] string? doc = null,
        CancellationToken cancellationToken = default) =>
        Output.Json(_svc.PredefinedPopulateAsync(model, scale, doc, cancellationToken), progress, "drw_predefined_populate");

    [McpServerTool(Name = "drw_view_move_scale", Title = "Move, rescale, rotate, isolate bodies, hide, or delete drawing view", ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = false)]
    [Description("Moves an existing drawing view to [x,y] sheet mm, changes its scale (e.g. \"1:2\", \"2:1\", or \"sheet\"), " +
                 "rotates it by angleDeg (e.g. 90 for horizontal flat patterns), isolates specific weldment/multi-body solid bodies (bodies: [\"BodyName\"]), " +
                 "shows/hides it (visible=false for BOM-only sheets), or deletes it (delete=true). Rebuilds and returns updated bounds.")]
    public async Task<string> DrwViewMoveScale(
        [Description("View name (drw_info lists views).")] string view,
        [Description("New view center [x,y] sheet mm from lower-left corner.")] double[]? centerMm = null,
        [Description("New view scale, e.g. \"1:2\", or \"sheet\" to follow sheet scale.")] string? scale = null,
        [Description("Optional view rotation angle in degrees (e.g. 90 for horizontal flat patterns).")] double? angleDeg = null,
        [Description("Show (true) or hide (false) the view (e.g. hide the BOM host view on a BOM-only A4 sheet).")] bool? visible = null,
        [Description("Optional list of solid body names (from body_list / model_cut_list) to isolate in this view (weldment detail sheets); pass [] to show all bodies.")] string[]? bodies = null,
        [Description("Delete the drawing view when true.")] bool delete = false,
        [Description(DocDesc)] string? doc = null,
        CancellationToken cancellationToken = default) =>
        ResultJson.Serialize(await _svc.ViewMoveScaleAsync(view, centerMm, scale, angleDeg, visible, bodies, delete, doc, cancellationToken));

    [McpServerTool(Name = "drw_dimension_edit", Title = "Move, label, or delete drawing dimension", ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = false)]
    [Description("Edits or deletes an existing display dimension in a drawing view: move its text to [x,y] sheet mm, set prefix/suffix " +
                 "(e.g. prefix \"4x \", suffix \" TYP\"), set arcCondition (\"center\" | \"min\" | \"max\" for overall outer-edge slot lengths), " +
                 "set arrowSide (\"inside\" | \"outside\" | \"smart\" | \"follow_doc\" to keep nested dimension arrows cleanly inside), or delete it (delete=true).")]
    public async Task<string> DrwDimensionEdit(
        [Description("View name (drw_info lists views).")] string view,
        [Description("Dimension name, e.g. \"RD6@Drawing View3\" or \"RD6\".")] string dimension,
        [Description("New dimension text position [x,y] sheet mm from lower-left corner.")] double[]? textAtMm = null,
        [Description("Optional prefix text before the dimension value, e.g. \"4x \".")] string? prefix = null,
        [Description("Optional suffix text after the dimension value, e.g. \" TYP\".")] string? suffix = null,
        [Description("Optional arc end condition for arc-to-arc dimensions (e.g. slots): center | min | max (use \"max\" for overall outer-edge slot length).")] string? arcCondition = null,
        [Description("Optional arrow placement: inside | outside | smart | follow_doc (use \"inside\" when external arrows collide with adjacent extension lines).")] string? arrowSide = null,
        [Description("Delete the dimension when true.")] bool delete = false,
        [Description(DocDesc)] string? doc = null,
        CancellationToken cancellationToken = default) =>
        ResultJson.Serialize(await _svc.DimensionEditAsync(view, dimension, textAtMm, prefix, suffix, arcCondition, arrowSide, delete, doc, cancellationToken));

    [McpServerTool(Name = "drw_note_list", Title = "List drawing notes and bend notes", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Lists all notes (including flat-pattern bend notes) in a drawing view or on the current sheet, returning each note's name, " +
                 "text, [x,y] position in sheet mm, and isBendNote flag.")]
    public async Task<string> DrwNoteList(
        [Description("View name (drw_info lists views); omit to list notes on the current sheet itself.")] string? view = null,
        [Description(DocDesc)] string? doc = null,
        CancellationToken cancellationToken = default) =>
        ResultJson.Serialize(await _svc.NoteListAsync(view, doc, cancellationToken));

    [McpServerTool(Name = "drw_note_move", Title = "Move or delete drawing note / bend note", ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = false)]
    [Description("Moves an existing drawing note or flat-pattern bend note to [x,y] sheet mm (use drw_note_list to get note names), " +
                 "or deletes it when delete=true.")]
    public async Task<string> DrwNoteMove(
        [Description("Note name from drw_note_list (e.g. \"DetailItem12\").")] string note,
        [Description("New position [x,y] sheet mm from lower-left corner.")] double[]? atMm = null,
        [Description("Delete the note when true.")] bool delete = false,
        [Description("View name holding the note (e.g. \"Drawing View5\"); omit for sheet-level notes.")] string? view = null,
        [Description(DocDesc)] string? doc = null,
        CancellationToken cancellationToken = default) =>
        ResultJson.Serialize(await _svc.NoteMoveAsync(note, atMm, delete, view, doc, cancellationToken));

    [McpServerTool(Name = "drw_balloons_arrange", Title = "Auto-arrange BOM balloons with zero crossing leaders and magnetic lines", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Automatically arranges all BOM balloons in a drawing view into a clean shortest-path perimeter halo outside the model, " +
                 "respecting A3 margins and the title-block keep-out zone, running 2-opt 2D segment uncrossing so ZERO balloon leaders cross, " +
                 "and optionally snapping each side onto native SOLIDWORKS Magnetic Lines.")]
    public async Task<string> DrwBalloonsArrange(
        [Description("View name holding the BOM balloons (drw_info lists views).")] string view,
        [Description("Offset outside the model bounding box in sheet mm (default 14).")] double marginMm = 14.0,
        [Description("Minimum center-to-center spacing between adjacent balloons in sheet mm (default 12).")] double spacingMm = 12.0,
        [Description("Insert native SOLIDWORKS Magnetic Lines along each balloon row/column and attach balloons (default true).")] bool magneticLines = true,
        [Description(DocDesc)] string? doc = null,
        CancellationToken cancellationToken = default) =>
        ResultJson.Serialize(await _svc.BalloonsArrangeAsync(view, marginMm, spacingMm, magneticLines, doc, cancellationToken));
}
