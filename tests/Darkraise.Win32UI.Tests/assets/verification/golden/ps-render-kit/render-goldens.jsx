// =====================================================================================
//  darkfoto — Photoshop reference-render kit  (Stage 3, Task 23 golden suite)
//  render-goldens.jsx
//
//  WHAT THIS DOES
//    Produces every Photoshop reference render ("ps-ref") the darkfoto engine's golden
//    tests are compared against: the 16 core blend modes at 8- and 16-bit, the composite
//    -semantics scenes (pass-through vs isolated group, a clipping chain, three mask
//    states) and a 3-point Curves adjustment. The exact scene definitions are the contract
//    in SCENES.md — this script implements them and Task 23's engine tests replicate them.
//
//  HOW TO RUN
//    Photoshop CC (any recent version): File > Scripts > Browse... > pick this file.
//    When prompted, select your darkfoto repository root folder (the folder that contains
//    "assets"). To skip the prompt, set REPO_ROOT below. Re-running is safe: it overwrites.
//    See README.md in this folder for step-by-step owner instructions.
//
//  LOCALE
//    Uses only Action Manager type-IDs and DOM enum properties (never localized menu
//    strings), so it runs identically on any Photoshop UI language. Use the English UI if
//    possible, but the script does not depend on it.
//
//  PNG DEPTH
//    Exports go through Save As (PNGSaveOptions), NOT Save for Web (which is 8-bit only), so
//    16-bit documents export as true 16-bit PNGs. Photoshop represents 16-bit internally as
//    15-bit + 1 (0..32768) and scales that to 0..65535 on PNG export; the golden tolerance
//    rows are the 8-bit deltas x257, which absorb this export scaling (doc 14).
// =====================================================================================

#target photoshop

// ============================ CONFIG =================================================
// Leave empty to be prompted for the repo root, or hard-code it, e.g.:
//   var REPO_ROOT = "D:/Repositories/darkfoto";
var REPO_ROOT = "";
// =====================================================================================

var SCRIPT_VERSION = "1.2.0";
var CANVAS = 256; // inputs are 256x256; every export is <= 512x512

function cID(s) {
    return charIDToTypeID(s);
}
function sID(s) {
    return stringIDToTypeID(s);
}

// -------------------------------- Instrumentation ------------------------------------
// Both logs live beside this script (path derived from $.fileName, not from REPO_ROOT), so they
// are written even when a failure happens during early setup — before REPO_ROOT is known or any
// per-scene try/catch is reached. render-progress.log gets one appended line per discrete
// operation (open, convert, mode set, export, ...); render-errors.log receives per-scene failures
// and any top-level fatal. Both are overwritten at script start (see resetLogs at the bottom).

var KIT_DIR = new File($.fileName).parent.fsName.replace(/\\/g, "/");
var PROGRESS_LOG = new File(KIT_DIR + "/render-progress.log");
var ERROR_LOG = new File(KIT_DIR + "/render-errors.log");
var lastMarker = "start";

function logHeader() {
    return "render-goldens.jsx v" + SCRIPT_VERSION + "  " + isoTimestamp() + "\n" + app.name + " " + app.version + "\n";
}

// Truncate both logs and stamp a header. Called first thing, before anything can throw.
function resetLogs() {
    PROGRESS_LOG.encoding = "UTF-8";
    PROGRESS_LOG.open("w");
    PROGRESS_LOG.write(logHeader() + "\n");
    PROGRESS_LOG.close();
    ERROR_LOG.encoding = "UTF-8";
    ERROR_LOG.open("w");
    ERROR_LOG.write(logHeader() + "\n");
    ERROR_LOG.close();
}

// Append one progress marker and remember it as the last step reached, so a generic fatal dialog
// can still be traced to the exact operation that threw.
function log(marker) {
    lastMarker = marker;
    PROGRESS_LOG.encoding = "UTF-8";
    PROGRESS_LOG.open("a");
    PROGRESS_LOG.write(isoTimestamp() + "  " + marker + "\n");
    PROGRESS_LOG.close();
}

function appendError(line) {
    ERROR_LOG.encoding = "UTF-8";
    ERROR_LOG.open("a");
    ERROR_LOG.write(line + "\n");
    ERROR_LOG.close();
}

// Record a top-level fatal with everything needed to pinpoint it: message, source line, script
// file, and the last progress marker reached before the throw.
function writeFatal(e) {
    appendError(
        "FATAL  " +
            isoTimestamp() +
            "\n  message : " +
            (e && e.message ? e.message : e) +
            "\n  line    : " +
            (e && e.line !== undefined ? e.line : "?") +
            "\n  file    : " +
            (e && e.fileName ? e.fileName : $.fileName) +
            "\n  lastStep: " +
            lastMarker
    );
}

// -------------------------------- IO helpers -----------------------------------------

function ensureFolder(path) {
    var f = new Folder(path);
    if (!f.exists) {
        var parent = f.parent;
        if (parent && !parent.exists) {
            ensureFolder(parent.fsName); // create the parent chain first (create() is not reliably recursive)
        }
        f.create();
    }
    return f;
}

function openDoc(file) {
    log("open " + file.name);
    var doc = app.open(file);
    app.activeDocument = doc;
    return doc;
}

// Opens backdrop.png as the base document; converts to 16-bit BEFORE any compositing when
// requested (mode-conversion-first, then blend — matching the engine's Expand8To16 order).
function openBackdropDoc(bits) {
    var doc = openDoc(BACKDROP_FILE);
    if (bits === 16) {
        log("convert backdrop to 16-bit");
        doc.bitsPerChannel = BitsPerChannelType.SIXTEEN;
    }
    return doc;
}

// Opens source.png and duplicates its single layer onto the top of targetDoc, aligned at
// (0,0) because both canvases are the same size. Cross-depth duplication auto-converts.
function addSourceLayer(targetDoc) {
    var srcDoc = openDoc(SOURCE_FILE);
    log("duplicate source layer into target");
    var dup = srcDoc.artLayers[0].duplicate(targetDoc, ElementPlacement.PLACEATBEGINNING);
    srcDoc.close(SaveOptions.DONOTSAVECHANGES);
    app.activeDocument = targetDoc;
    targetDoc.activeLayer = dup;
    return dup;
}

function saveAsPng(doc, path) {
    var opts = new PNGSaveOptions();
    opts.compression = 6;
    opts.interlaced = false;
    log("export " + new File(path).name);
    // asCopy=true so the document is never marked dirty; extension lowercase.
    doc.saveAs(new File(path), opts, true, Extension.LOWERCASE);
}

// -------------------------------- Action Manager helpers -----------------------------

// New Invert adjustment layer, added above the active layer and left active.
function makeInvertAdjustment() {
    var d = new ActionDescriptor();
    var ref = new ActionReference();
    ref.putClass(cID("AdjL"));
    d.putReference(cID("null"), ref);
    var dType = new ActionDescriptor();
    var dInvert = new ActionDescriptor();
    dType.putObject(cID("Type"), cID("Invr"), dInvert);
    d.putObject(cID("Usng"), cID("AdjL"), dType);
    executeAction(cID("Mk  "), d, DialogModes.NO);
}

// New Curves adjustment layer on the composite channel with the given [input,output] points
// (both 0..255; Photoshop's Curves descriptor is 0..255 regardless of document bit depth).
function makeCurvesAdjustment(points) {
    var d = new ActionDescriptor();
    var ref = new ActionReference();
    ref.putClass(cID("AdjL"));
    d.putReference(cID("null"), ref);

    var dCurves = new ActionDescriptor();
    dCurves.putEnumerated(sID("presetKind"), sID("presetKindType"), sID("presetKindCustom"));

    var chList = new ActionList();
    var dChannel = new ActionDescriptor();
    var chRef = new ActionReference();
    chRef.putEnumerated(cID("Chnl"), cID("Chnl"), cID("Cmps")); // composite channel
    dChannel.putReference(cID("Chnl"), chRef);

    var ptList = new ActionList();
    for (var i = 0; i < points.length; i++) {
        var dPt = new ActionDescriptor();
        dPt.putDouble(cID("Hrzn"), points[i][0]); // input
        dPt.putDouble(cID("Vrtc"), points[i][1]); // output
        ptList.putObject(cID("Pnt "), dPt);
    }
    dChannel.putList(cID("Crv "), ptList);
    chList.putObject(cID("CrvA"), dChannel);
    dCurves.putList(cID("Adjs"), chList);

    var dType = new ActionDescriptor();
    dType.putObject(cID("Type"), cID("Crvs"), dCurves);
    d.putObject(cID("Usng"), cID("AdjL"), dType);
    executeAction(cID("Mk  "), d, DialogModes.NO);
}

// Adds a reveal-all (white) user layer mask to the active layer.
function addRevealAllMask() {
    var d = new ActionDescriptor();
    d.putClass(cID("Nw  "), cID("Chnl"));
    var ref = new ActionReference();
    ref.putEnumerated(cID("Chnl"), cID("Chnl"), cID("Msk "));
    d.putReference(cID("At  "), ref);
    d.putEnumerated(cID("Usng"), cID("UsrM"), cID("RvlA"));
    executeAction(cID("Mk  "), d, DialogModes.NO);
}

// Target the active layer's mask channel for editing (so fills land in the mask).
function selectMaskChannel() {
    var d = new ActionDescriptor();
    var ref = new ActionReference();
    ref.putEnumerated(cID("Chnl"), cID("Chnl"), cID("Msk "));
    d.putReference(cID("null"), ref);
    executeAction(cID("slct"), d, DialogModes.NO);
}

// Back to the RGB composite channel.
function selectRgbComposite() {
    var d = new ActionDescriptor();
    var ref = new ActionReference();
    ref.putEnumerated(cID("Chnl"), cID("Chnl"), cID("RGB "));
    d.putReference(cID("null"), ref);
    executeAction(cID("slct"), d, DialogModes.NO);
}

// Set a boolean layer property (userMaskLinked / userMaskEnabled) on the active layer via the
// `set` event. The new value must live inside the `T   ` ("To") object descriptor keyed as a
// layer: a boolean placed directly on the top-level descriptor makes `setd` fail with a generic
// program error on current Photoshop. Mirrors ScriptListener's Unlink/Disable Layer Mask output.
function setLayerMaskBool(stringId, value) {
    var d = new ActionDescriptor();
    var ref = new ActionReference();
    ref.putEnumerated(cID("Lyr "), cID("Ordn"), cID("Trgt"));
    d.putReference(cID("null"), ref);
    var dTo = new ActionDescriptor();
    dTo.putBoolean(sID(stringId), value);
    d.putObject(cID("T   "), cID("Lyr "), dTo);
    executeAction(cID("setd"), d, DialogModes.NO);
}

function setMaskLinked(linked) {
    setLayerMaskBool("userMaskLinked", linked);
}

function setMaskEnabled(enabled) {
    setLayerMaskBool("userMaskEnabled", enabled);
}

// Paints a filled black rectangle [l,t]-(r,b) into the active layer's mask.
function paintMaskRect(doc, l, t, r, b) {
    selectMaskChannel();
    doc.selection.select([
        [l, t],
        [r, t],
        [r, b],
        [l, b],
    ]);
    var black = new SolidColor();
    black.rgb.red = 0;
    black.rgb.green = 0;
    black.rgb.blue = 0;
    doc.selection.fill(black);
    doc.selection.deselect();
    selectRgbComposite();
}

// -------------------------------- Scene renderers ------------------------------------

// Backdrop (bottom) + source (top) with the given DOM blend mode; flatten; export.
function renderBlendMode(engineName, psMode, bits) {
    var doc = openBackdropDoc(bits);
    var s = addSourceLayer(doc);
    log("set blendMode " + engineName);
    s.blendMode = psMode;
    s.opacity = 100.0;
    log("flatten " + engineName + "-" + bits);
    doc.flatten();
    saveAsPng(doc, BLEND_DIR + "/" + engineName + "-" + bits + ".png");
    doc.close(SaveOptions.DONOTSAVECHANGES);
}

// Pass-through vs isolated group. The single group child is the source layer set to MULTIPLY
// at 50% opacity: a NON-Normal child is required so pass-through and isolated composites
// actually differ (a Normal single child renders identically in both, defeating the test —
// see SCENES.md). isolated=true sets the group to Normal (isolates); false = Pass Through.
function renderPassThrough(isolated) {
    var doc = openBackdropDoc(8);
    var grp = doc.layerSets.add();
    var s = addSourceLayer(doc); // lands above the (empty) group
    s.blendMode = BlendMode.MULTIPLY;
    s.opacity = 50.0;
    s.move(grp, ElementPlacement.INSIDE);
    grp.blendMode = isolated ? BlendMode.NORMAL : BlendMode.PASSTHROUGH;
    grp.opacity = 100.0;
    log("flatten " + (isolated ? "isolated" : "passthrough"));
    doc.flatten();
    saveAsPng(doc, COMP_DIR + "/" + (isolated ? "isolated.png" : "passthrough.png"));
    doc.close(SaveOptions.DONOTSAVECHANGES);
}

// Clipping unit: backdrop; base = source with the right half deleted (left-half footprint);
// a clipped solid-colour layer @50% Normal; a clipped Invert adjustment. Both clipped layers
// clip to the base (the nearest unclipped layer below the run).
function renderClipping() {
    var doc = openBackdropDoc(8);
    var base = addSourceLayer(doc);
    base.name = "base";
    doc.activeLayer = base;
    doc.selection.select([
        [128, 0],
        [CANVAS, 0],
        [CANVAS, CANVAS],
        [128, CANVAS],
    ]);
    doc.selection.clear(); // delete right half -> transparent
    doc.selection.deselect();

    var solid = doc.artLayers.add(); // above base
    solid.name = "clip-solid";
    doc.activeLayer = solid;
    var col = new SolidColor();
    col.rgb.red = 255;
    col.rgb.green = 96;
    col.rgb.blue = 0;
    doc.selection.selectAll();
    doc.selection.fill(col);
    doc.selection.deselect();
    solid.opacity = 50.0;
    solid.blendMode = BlendMode.NORMAL;
    solid.grouped = true; // clip to base

    makeInvertAdjustment(); // above solid, active
    doc.activeLayer.grouped = true; // clip to base

    log("flatten clipping-chain");
    doc.flatten();
    saveAsPng(doc, COMP_DIR + "/clipping-chain.png");
    doc.close(SaveOptions.DONOTSAVECHANGES);
}

// Mask scenes. "default": reveal-all mask with a centred 128x128 black rectangle. "unlinked":
// the same rectangle offset by (+32,+32) (equivalent to moving an unlinked mask), plus the
// userMaskLinked=false flag. "disabled": the default rectangle but the mask disabled, so the
// layer composites fully (mask ignored on flatten).
function renderMask(variant) {
    var doc = openBackdropDoc(8);
    var s = addSourceLayer(doc);
    doc.activeLayer = s;
    log("mask-" + variant + ": add reveal-all mask");
    addRevealAllMask();
    // Painting the black rectangle at its shifted position is the reproducible equivalent of moving
    // an unlinked mask (SCENES.md), so it avoids depending on the move tool's unverified edge fill.
    var left = variant === "unlinked" ? 96 : 64;
    var top = variant === "unlinked" ? 96 : 64;
    log("mask-" + variant + ": paint mask rect");
    paintMaskRect(doc, left, top, left + 128, top + 128);
    if (variant === "unlinked") {
        log("mask-unlinked: set userMaskLinked=false");
        setMaskLinked(false);
    }
    if (variant === "disabled") {
        log("mask-disabled: set userMaskEnabled=false");
        setMaskEnabled(false);
    }
    log("flatten mask-" + variant);
    doc.flatten();
    saveAsPng(doc, COMP_DIR + "/mask-" + variant + ".png");
    doc.close(SaveOptions.DONOTSAVECHANGES);
}

// 3-point Curves {(0,0),(0.25,0.5),(1,1)} over the backdrop; flatten; export.
function renderCurves(bits) {
    var doc = openBackdropDoc(bits);
    makeCurvesAdjustment([
        [0, 0],
        [64, 128], // 0.25 -> 0.5  (63.75/127.5 rounded)
        [255, 255],
    ]);
    log("flatten curves-" + bits);
    doc.flatten();
    saveAsPng(doc, CURVES_DIR + "/composite-3pt-" + bits + ".png");
    doc.close(SaveOptions.DONOTSAVECHANGES);
}

// -------------------------------- Provenance -----------------------------------------

function pad2(n) {
    return (n < 10 ? "0" : "") + n;
}

function isoTimestamp() {
    var d = new Date();
    return (
        d.getFullYear() +
        "-" +
        pad2(d.getMonth() + 1) +
        "-" +
        pad2(d.getDate()) +
        "T" +
        pad2(d.getHours()) +
        ":" +
        pad2(d.getMinutes()) +
        ":" +
        pad2(d.getSeconds())
    );
}

function writeProvenance(dir) {
    var f = new File(dir + "/provenance.json");
    f.encoding = "UTF-8";
    f.open("w");
    f.write("{\n");
    f.write('  "generatedBy": "render-goldens.jsx",\n');
    f.write('  "scriptVersion": "' + SCRIPT_VERSION + '",\n');
    f.write('  "photoshopName": "' + app.name + '",\n');
    f.write('  "photoshopVersion": "' + app.version + '",\n');
    f.write('  "os": "' + $.os + '",\n');
    f.write('  "timestamp": "' + isoTimestamp() + '",\n');
    f.write(
        '  "note": "16-bit rendered at Photoshop internal 15-bit (0-32768), PNG-exported to 0-65535; the x257 tolerance rows absorb the export scaling."\n'
    );
    f.write("}\n");
    f.close();
}

// -------------------------------- Driver ---------------------------------------------

var errors = [];
var written = 0;

function step(label, fn) {
    log("BEGIN " + label);
    try {
        fn();
        written++;
        log("END " + label);
    } catch (e) {
        var msg = label + ": " + (e && e.message ? e.message : e) + " [line " + (e && e.line !== undefined ? e.line : "?") + "]";
        errors.push(msg);
        appendError(msg);
        log("FAIL " + label);
        // Close any stray document left open by the failed step so the next one starts clean.
        try {
            while (app.documents.length > 0) {
                app.activeDocument.close(SaveOptions.DONOTSAVECHANGES);
            }
        } catch (e2) {}
    }
}

function main() {
    log("main: resolve repo root");
    if (!REPO_ROOT) {
        var picked = Folder.selectDialog("Select the darkfoto repository root folder");
        if (picked === null) {
            log("main: repo-root prompt cancelled");
            return; // user cancelled
        }
        REPO_ROOT = picked.fsName;
    }
    REPO_ROOT = REPO_ROOT.replace(/\\/g, "/").replace(/\/+$/, "");
    log("main: repo root = " + REPO_ROOT);

    var goldenRoot = REPO_ROOT + "/assets/verification/golden";
    BACKDROP_FILE = new File(goldenRoot + "/blend-modes/inputs/backdrop.png");
    SOURCE_FILE = new File(goldenRoot + "/blend-modes/inputs/source.png");
    if (!BACKDROP_FILE.exists || !SOURCE_FILE.exists) {
        alert(
            "Inputs not found under:\n" +
                goldenRoot +
                "/blend-modes/inputs/\n\n" +
                "Generate them first with:  dfverify gen-golden-inputs\n" +
                "then re-run this script and pick the repo root."
        );
        return;
    }

    log("main: inputs found");

    BLEND_DIR = ensureFolder(goldenRoot + "/blend-modes/ps-ref").fsName.replace(/\\/g, "/");
    COMP_DIR = ensureFolder(goldenRoot + "/compositing/ps-ref").fsName.replace(/\\/g, "/");
    CURVES_DIR = ensureFolder(goldenRoot + "/curves/ps-ref").fsName.replace(/\\/g, "/");
    log("main: output dirs ready");

    // Engine BlendMode name -> Photoshop DOM blend mode (the 16 core modes; doc 02). Resolving
    // these enum constants is where a bad DOM name throws "Invalid enumeration value"; the marker
    // below is the last one recorded if that happens.
    log("main: build blend-mode table");
    var modes = [
        ["Normal", BlendMode.NORMAL],
        ["Multiply", BlendMode.MULTIPLY],
        ["Screen", BlendMode.SCREEN],
        ["Overlay", BlendMode.OVERLAY],
        ["SoftLight", BlendMode.SOFTLIGHT],
        ["HardLight", BlendMode.HARDLIGHT],
        ["ColorDodge", BlendMode.COLORDODGE],
        ["ColorBurn", BlendMode.COLORBURN],
        ["LinearDodge", BlendMode.LINEARDODGE], // Photoshop "Linear Dodge (Add)"
        ["Darken", BlendMode.DARKEN],
        ["Lighten", BlendMode.LIGHTEN],
        ["Difference", BlendMode.DIFFERENCE],
        ["Hue", BlendMode.HUE],
        ["Saturation", BlendMode.SATURATION],
        ["Color", BlendMode.COLORBLEND], // DOM name for "Color" is COLORBLEND, not COLOR
        ["Luminosity", BlendMode.LUMINOSITY],
    ];
    log("main: blend-mode table ready (" + modes.length + " modes)");

    for (var i = 0; i < modes.length; i++) {
        (function (name, mode) {
            step("blend " + name + "-8", function () {
                renderBlendMode(name, mode, 8);
            });
            step("blend " + name + "-16", function () {
                renderBlendMode(name, mode, 16);
            });
        })(modes[i][0], modes[i][1]);
    }

    step("compositing passthrough", function () {
        renderPassThrough(false);
    });
    step("compositing isolated", function () {
        renderPassThrough(true);
    });
    step("compositing clipping-chain", function () {
        renderClipping();
    });
    step("compositing mask-default", function () {
        renderMask("default");
    });
    step("compositing mask-unlinked", function () {
        renderMask("unlinked");
    });
    step("compositing mask-disabled", function () {
        renderMask("disabled");
    });

    step("curves composite-3pt-8", function () {
        renderCurves(8);
    });
    step("curves composite-3pt-16", function () {
        renderCurves(16);
    });

    // Provenance beside each render set (doc 14: provenance stored beside each render).
    log("main: write provenance");
    try {
        writeProvenance(BLEND_DIR);
        writeProvenance(COMP_DIR);
        writeProvenance(CURVES_DIR);
    } catch (e) {
        var pmsg = "provenance: " + (e && e.message ? e.message : e);
        errors.push(pmsg);
        appendError(pmsg);
    }

    // Per-scene failures were appended to render-errors.log as they happened (see step()). On a
    // fully clean pass, drop the header-only log so a stale one never lingers.
    if (errors.length === 0 && ERROR_LOG.exists) {
        ERROR_LOG.remove();
    }
    log("main: complete (" + written + " renders, " + errors.length + " errors)");

    alert(
        "darkfoto render kit finished.\n\n" +
            "Renders written: " +
            written +
            " (expected 40)\n" +
            "Errors: " +
            errors.length +
            (errors.length > 0
                ? "\n\nSee render-errors.log (and render-progress.log) in the ps-render-kit folder and send them back."
                : "")
    );
}

// File objects assigned in main(), declared here so the scene helpers can see them.
var BACKDROP_FILE, SOURCE_FILE, BLEND_DIR, COMP_DIR, CURVES_DIR;

// Overwrite both logs before anything can throw, then run the whole body inside one try/catch.
// This is the safety net for the failure that motivated v1.1.0: an invalid DOM enum resolved
// during early setup threw "Invalid enumeration value" before any per-scene try/catch was reached,
// so nothing was logged and only a bare fatal dialog appeared. Now every such throw is recorded
// to render-errors.log with e.message, e.line, $.fileName, and the last progress marker.
resetLogs();
log("boot");

// Suppress modal dialogs (profile mismatches etc.) and force pixel ruler units so selection
// coordinates are literal pixels; both are restored afterward.
var savedDialogs, savedUnits;
try {
    savedDialogs = app.displayDialogs;
    savedUnits = app.preferences.rulerUnits;
    app.displayDialogs = DialogModes.NO;
    app.preferences.rulerUnits = Units.PIXELS;
    log("prefs set (dialogs off, pixel units)");
    main();
} catch (e) {
    writeFatal(e);
    alert(
        "render-goldens.jsx fatal error:\n" +
            (e && e.message ? e.message : e) +
            "\n\nLast step reached: " +
            lastMarker +
            "\n\nSend render-errors.log and render-progress.log from the ps-render-kit folder to a developer."
    );
} finally {
    try {
        if (savedUnits !== undefined) {
            app.preferences.rulerUnits = savedUnits;
        }
    } catch (eU) {}
    try {
        if (savedDialogs !== undefined) {
            app.displayDialogs = savedDialogs;
        }
    } catch (eD) {}
}
