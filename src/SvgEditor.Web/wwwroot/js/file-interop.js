window.svgEditorFile = {
    openFilePicker: function () {
        return new Promise(function (resolve, reject) {
            const input = document.createElement('input');
            input.type = 'file';
            input.accept = '.svg,image/svg+xml';
            input.onchange = function () {
                const file = input.files[0];
                if (!file) { resolve(null); return; }
                if (file.size > 8 * 1024 * 1024) {
                    reject(new Error('SVG exceeds the supported 8 MiB file size.'));
                    return;
                }
                const reader = new FileReader();
                reader.onload = function (e) { resolve(e.target.result); };
                reader.onerror = function () { resolve(null); };
                reader.readAsText(file);
            };
            input.oncancel = function () { resolve(null); };
            input.click();
        });
    },
    confirmSourceExport: function () {
        return window.confirm('This SVG contains content that is restricted in the editor preview. The exported source may contain active or external content. Export anyway?');
    },
    downloadFile: function (filename, content) {
        const blob = new Blob([content], { type: 'image/svg+xml' });
        const url = URL.createObjectURL(blob);
        const a = document.createElement('a');
        a.href = url;
        a.download = filename;
        document.body.appendChild(a);
        a.click();
        document.body.removeChild(a);
        URL.revokeObjectURL(url);
    }
};
