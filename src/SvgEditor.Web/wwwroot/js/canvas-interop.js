window.svgEditorCanvas = (function () {
    let dotNetRef = null;
    let svgElement = null;
    let isDragging = false;
    let isFencing = false;
    let isResizing = false;
    let resizeHandle = null;
    let lastSvgPoint = null;
    let inputQueue = Promise.resolve();
    let generation = 0;
    let pendingInput = 0;

    // Serialize the JS-to-.NET input boundary so start, move and release
    // callbacks cannot overtake one another.
    function queueCall(method, ...args) {
        const ref = dotNetRef;
        const svg = svgElement;
        const current = generation;
        if (!ref || !svg) return;

        pendingInput++;
        svg.setAttribute('aria-busy', 'true');
        inputQueue = inputQueue.then(async () => {
            if (generation === current && dotNetRef === ref) {
                await ref.invokeMethodAsync(method, ...args);
            }
        }).catch(error => {
            if (generation === current)
                console.error('SvgEditor input operation failed', error);
        }).finally(() => {
            if (generation === current) {
                pendingInput--;
                if (pendingInput === 0)
                    svg.setAttribute('aria-busy', 'false');
            }
        });
    }

    function getSvgPoint(evt) {
        const pt = svgElement.createSVGPoint();
        pt.x = evt.clientX;
        pt.y = evt.clientY;
        const ctm = svgElement.getScreenCTM();
        if (!ctm) return null;
        return pt.matrixTransform(ctm.inverse());
    }

    function onMouseDown(evt) {
        if (evt.button !== 0 || !dotNetRef || !svgElement) return;
        let target = evt.target;

        // Check if the click is on a resize handle
        if (target.getAttribute && target.getAttribute('data-resize-handle')) {
            evt.preventDefault();
            isResizing = true;
            isDragging = false;
            isFencing = false;
            resizeHandle = target.getAttribute('data-resize-handle');
            lastSvgPoint = getSvgPoint(evt);
            queueCall('OnResizeHandleMouseDown', resizeHandle,
                lastSvgPoint ? lastSvgPoint.x : 0,
                lastSvgPoint ? lastSvgPoint.y : 0);
            return;
        }

        // Walk up from the click target to find the nearest element with a data-element-id.
        // Elements inside raw markup (e.g. <defs> children) won't have one,
        // so we skip them until we reach a managed element or the SVG root.
        while (target && target !== svgElement) {
            if (target.getAttribute && target.getAttribute('data-element-id')) break;
            target = target.parentElement;
        }
        const elementId = target && target !== svgElement
            ? target.getAttribute('data-element-id')
            : null;

        lastSvgPoint = getSvgPoint(evt);
        const ctrlKey = evt.ctrlKey || evt.metaKey;

        if (elementId && !ctrlKey) {
            evt.preventDefault();
            isDragging = true;
            isFencing = false;
            queueCall('OnElementMouseDown', elementId,
                lastSvgPoint ? lastSvgPoint.x : 0,
                lastSvgPoint ? lastSvgPoint.y : 0,
                ctrlKey);
        } else if (elementId) {
            // Ctrl+click on element: toggle selection and start potential fence
            evt.preventDefault();
            isDragging = false;
            isFencing = true;
            queueCall('OnElementMouseDown', elementId,
                lastSvgPoint ? lastSvgPoint.x : 0,
                lastSvgPoint ? lastSvgPoint.y : 0,
                ctrlKey);
        } else if (target === svgElement || target === evt.target) {
            evt.preventDefault();
            isDragging = false;
            isFencing = true;
            queueCall('OnCanvasMouseDown',
                lastSvgPoint ? lastSvgPoint.x : 0,
                lastSvgPoint ? lastSvgPoint.y : 0,
                ctrlKey);
        }
    }

    function onMouseMove(evt) {
        if (!isDragging && !isFencing && !isResizing) return;
        if (!lastSvgPoint) return;
        evt.preventDefault();
        const pt = getSvgPoint(evt);
        if (!pt) return;
        const dx = pt.x - lastSvgPoint.x;
        const dy = pt.y - lastSvgPoint.y;
        lastSvgPoint = pt;
        if (dx === 0 && dy === 0) return;
        if (isResizing) {
            queueCall('OnResizeMouseMove', dx, dy, pt.x, pt.y);
        } else {
            queueCall('OnMouseMove', dx, dy, pt.x, pt.y);
        }
    }

    function onMouseUp(evt) {
        if (!isDragging && !isFencing && !isResizing) return;
        // Account for a release position not delivered as a separate move.
        onMouseMove(evt);
        const pt = getSvgPoint(evt);
        const wasResizing = isResizing;
        isDragging = false;
        isFencing = false;
        isResizing = false;
        resizeHandle = null;
        lastSvgPoint = null;
        if (wasResizing) {
            queueCall('OnResizeMouseUp');
        } else {
            queueCall('OnMouseUp',
                pt ? pt.x : 0,
                pt ? pt.y : 0);
        }
    }

    function onKeyDown(evt) {
        if (!dotNetRef) return;
        var tag = evt.target && evt.target.tagName;
        if (tag === 'INPUT' || tag === 'TEXTAREA' || (evt.target && evt.target.isContentEditable)) return;
        var ctrl = evt.ctrlKey || evt.metaKey;
        if (ctrl && evt.key === 'z' && !evt.shiftKey) {
            evt.preventDefault();
            queueCall('OnKeyDown', 'undo');
        } else if (ctrl && (evt.key === 'y' || (evt.key === 'z' && evt.shiftKey))) {
            evt.preventDefault();
            queueCall('OnKeyDown', 'redo');
        } else if (evt.key === 'Delete' || evt.key === 'Backspace') {
            evt.preventDefault();
            queueCall('OnKeyDown', 'delete');
        } else if (evt.key === 'ArrowUp') {
            evt.preventDefault();
            queueCall('OnKeyDown', 'arrowup');
        } else if (evt.key === 'ArrowDown') {
            evt.preventDefault();
            queueCall('OnKeyDown', 'arrowdown');
        } else if (evt.key === 'ArrowLeft') {
            evt.preventDefault();
            queueCall('OnKeyDown', 'arrowleft');
        } else if (evt.key === 'ArrowRight') {
            evt.preventDefault();
            queueCall('OnKeyDown', 'arrowright');
        }
    }

    return {
        initCanvas: function (ref, svg) {
            generation++;
            pendingInput = 0;
            inputQueue = Promise.resolve();
            dotNetRef = ref;
            svgElement = svg;
            svg.addEventListener('mousedown', onMouseDown);
            window.addEventListener('mousemove', onMouseMove);
            window.addEventListener('mouseup', onMouseUp);
            window.addEventListener('keydown', onKeyDown);
            svg.setAttribute('aria-busy', 'false');
            svg.setAttribute('data-editor-ready', 'true');
        },
        dispose: function () {
            generation++;
            pendingInput = 0;
            inputQueue = Promise.resolve();
            if (svgElement) {
                svgElement.removeAttribute('data-editor-ready');
                svgElement.removeAttribute('aria-busy');
                svgElement.removeEventListener('mousedown', onMouseDown);
                svgElement = null;
            }
            window.removeEventListener('mousemove', onMouseMove);
            window.removeEventListener('mouseup', onMouseUp);
            window.removeEventListener('keydown', onKeyDown);
            dotNetRef = null;
            isDragging = false;
            isFencing = false;
            isResizing = false;
            resizeHandle = null;
            lastSvgPoint = null;
        }
    };
})();
