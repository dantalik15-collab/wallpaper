(() => {
    'use strict';
    function channel() {
        const listeners = new Set();
        let latest;
        const subscribe = fn => {
            listeners.add(fn);
            if (latest !== undefined) fn(latest);
            return () => listeners.delete(fn);
        };
        const emit = value => {
            latest = Object.freeze(value);
            for (const fn of listeners) {
                try { fn(latest); } catch (err) { console.error(err); }
            }
        };
        return { subscribe, emit };
    }
    const audio = channel(), mouse = channel(), settings = channel(), playback = channel();
    Object.defineProperty(window, 'Lunarion', {value: Object.freeze({
        audio: {onUpdate: audio.subscribe}, mouse: {onMove: mouse.subscribe},
        settings: {onChange: settings.subscribe}, playback: {onChange: playback.subscribe}
    })});
    // One-way delivery. The native side never evaluates messages from the page.
    window.addEventListener('lunarion-frame', ({detail}) => {
        if (detail.settings) settings.emit(detail.settings);
        if (detail.mouse) mouse.emit(detail.mouse);
        if (detail.audio) {
            const bands = Object.freeze(detail.audio);
            const peak = (a,b) => Math.max(...bands.slice(a,b));
            audio.emit({bands,bass:peak(0,6),mid:peak(6,17),treble:peak(17,26)});
        }
        if ('paused' in detail) playback.emit({paused:detail.paused});
    });
})();
