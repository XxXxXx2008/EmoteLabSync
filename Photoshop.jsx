// Called on Photoshop's main thread. Never change other documents or the user's preferences.
(function (job) {
    function same(a, b) { return a.toLowerCase() === b.toLowerCase(); }
    function path(d) {
        try { return d.fullName.fsName; } catch (_) { return ""; }
    }
    function visibility(layers) {
        var bits = "";
        for (var i = 0; i < layers.length; i++) {
            var l = layers[i];
            bits += l.visible ? "1" : "0";
            if (l.typename === "LayerSet" && l.visible) bits += "(" + visibility(l.layers) + ")";
        }
        return bits;
    }
    function state(d) {
        var s = stringIDToTypeID, r = new ActionReference();
        r.putEnumerated(s("historyState"), s("ordinal"), s("targetEnum"));
        return executeActionGet(r).getInteger(s("ID")) + ":" + visibility(d.layers);
    }
    function info(d, tag) {
        return [tag, d.id, state(d), d.saved ? "1" : "0", path(d)].join("|");
    }
    function editing(file) {
        for (var i = 0; i < app.documents.length; i++) {
            if (same(path(app.documents[i]), file.fsName)) return app.documents[i];
        }
        return null;
    }
    var d, record, file, i, previous, opts;
    if (job.op === "open" || job.op === "find") {
        file = new File(job.psd);
        d = editing(file);
        if (job.op === "find") return d ? "FOUND" : "CLOSED";
        previous = app.displayDialogs;
        try {
            app.displayDialogs = DialogModes.NO;
            if (d) app.activeDocument = d;
            else if (file.exists) d = app.open(file);
            else {
                d = app.open(new File(job.src));
                try {
                    d.activeLayer.name = "原贴图";
                    var draw = d.artLayers.add();
                    draw.name = "绘制";
                    opts = new PhotoshopSaveOptions();
                    opts.layers = true;
                    opts.embedColorProfile = true;
                    d.saveAs(file, opts, false, Extension.LOWERCASE);
                } catch (error) {
                    d.close(SaveOptions.DONOTSAVECHANGES);
                    throw error;
                }
            }
            if (!same(path(d), file.fsName)) return "WRONGFILE";
            app.bringToFront();
            return info(d, "OPEN");
        } finally { app.displayDialogs = previous; }
    }
    if (!app.documents.length) return "EMPTY";
    d = app.activeDocument;
    for (i = 0; i < job.docs.length; i++) {
        if (job.docs[i].id === d.id) { record = job.docs[i]; break; }
    }
    if (!record || !same(path(d), record.psd)) return "OTHER";
    if (!job.force && record.blocked) return "BLOCKED|" + d.id;
    var token = state(d);
    if (!job.force && token === record.stamp) {
        return ["IDLE", d.id, token, d.saved ? "1" : "0", path(d)].join("|");
    }
    if (d.width.as("px") !== record.w || d.height.as("px") !== record.h ||
        d.mode !== DocumentMode.RGB || d.bitsPerChannel !== BitsPerChannelType.EIGHT)
        return "SIZE|" + d.id;
    previous = app.displayDialogs;
    try {
        app.displayDialogs = DialogModes.NO;
        opts = new PNGSaveOptions();
        opts.compression = 1;
        opts.interlaced = false;
        d.saveAs(new File(job.dest), opts, true, Extension.LOWERCASE);
        return info(d, "PNG");
    } finally { app.displayDialogs = previous; }
})(/*JOB*/);
