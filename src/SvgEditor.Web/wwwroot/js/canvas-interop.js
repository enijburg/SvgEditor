window.svgEditorCanvas = (function () {
    let dotNetRef = null;
    let svgElement = null;
    let isDragging = false;
    let isFencing = false;
    let isResizing = false;
    let resizeHandle = null;
    let lastSvgPoint = null;
    let lastClientPoint = null;
    let gestureInverse = null;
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

    function beginPointer(evt) {
        const ctm = svgElement.getScreenCTM();
        if (!ctm) return false;
        const inverse = ctm.inverse();
        const point = new DOMPoint(evt.clientX, evt.clientY).matrixTransform(inverse);
        if (!Number.isFinite(point.x) || !Number.isFinite(point.y)) return false;

        // A selection may change toolbar height and thus the canvas CTM.
        // Freeze the gesture coordinate frame at pointer-down. Only actual
        // pointer displacement can move geometry; layout movement cannot.
        gestureInverse = inverse;
        lastClientPoint = { x: evt.clientX, y: evt.clientY };
        lastSvgPoint = { x: point.x, y: point.y };
        return true;
    }

    function resetPointer() {
        lastSvgPoint = null;
        lastClientPoint = null;
        gestureInverse = null;
    }

    function onMouseDown(evt) {
        if (evt.button !== 0 || !dotNetRef || !svgElement) return;
        if (!beginPointer(evt)) return;
        let target = evt.target;

        // Check if the click is on a resize handle
        if (target.getAttribute && target.getAttribute('data-resize-handle')) {
            evt.preventDefault();
            isResizing = true;
            isDragging = false;
            isFencing = false;
            resizeHandle = target.getAttribute('data-resize-handle');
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
        if (!lastSvgPoint || !lastClientPoint || !gestureInverse) return;
        evt.preventDefault();
        const clientDx = evt.clientX - lastClientPoint.x;
        const clientDy = evt.clientY - lastClientPoint.y;
        if (clientDx === 0 && clientDy === 0) return;
        const dx = gestureInverse.a * clientDx + gestureInverse.c * clientDy;
        const dy = gestureInverse.b * clientDx + gestureInverse.d * clientDy;
        if (!Number.isFinite(dx) || !Number.isFinite(dy)) return;
        const pt = { x: lastSvgPoint.x + dx, y: lastSvgPoint.y + dy };
        lastClientPoint = { x: evt.clientX, y: evt.clientY };
        lastSvgPoint = pt;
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
        const pt = lastSvgPoint;
        const wasResizing = isResizing;
        isDragging = false;
        isFencing = false;
        isResizing = false;
        resizeHandle = null;
        resetPointer();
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
            resetPointer();
        }
    };
})();
