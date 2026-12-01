// The five D-Bus handlers of extension.js, driven against the mutter stub: no GNOME, no bus.
// JSON literals below are field-for-field copies of src/Tiler/Dbus/HelperDtos.cs.
import assert from 'node:assert/strict';
import { describe, it } from 'node:test';

import './_setup.mjs';
import { makeGlobal } from './_mutter.mjs';

const { default: Extension } = await import('../extension.js');

function install(options) {
    const mutter = makeGlobal(options);
    globalThis.global = mutter.global;
    return mutter;
}

const editor = {
    id: 3,
    title: 'Editor',
    focused: true,
    monitor: 0,
    client: { x: 100, y: 200, width: 800, height: 600 },
};

describe('List', () => {
    it('returns every window field-for-field, clamped monitor and empty title included', () => {
        install({
            windows: [
                editor,
                {
                    id: 7,
                    title: null,
                    focused: false,
                    monitor: -1,
                    client: { x: 0, y: 0, width: 320, height: 240 },
                },
            ],
        });

        assert.deepEqual(JSON.parse(new Extension().List()), [
            { id: 3, title: 'Editor', focused: true, monitor: 0, x: 100, y: 200, width: 800, height: 600 },
            { id: 7, title: '', focused: false, monitor: 0, x: 0, y: 0, width: 320, height: 240 },
        ]);
    });

    it('returns "[]" on an empty display', () => {
        install();

        assert.deepEqual(JSON.parse(new Extension().List()), []);
    });
});

describe('GetFocused', () => {
    it('returns [id, title] for the focused window', () => {
        install({ windows: [editor] });

        assert.deepEqual(new Extension().GetFocused(), [3, 'Editor']);
    });

    it('returns [id, ""] when the focused window has no title', () => {
        install({ windows: [{ ...editor, title: null }] });

        assert.deepEqual(new Extension().GetFocused(), [3, '']);
    });

    it('returns [0, ""] when nothing has focus', () => {
        install({ windows: [{ ...editor, focused: false }] });

        assert.deepEqual(new Extension().GetFocused(), [0, '']);
    });
});

describe('GetMonitors', () => {
    it('returns every monitor field-for-field', () => {
        install({
            monitors: [
                {
                    x: 0, y: 0, width: 1920, height: 1080,
                    work: { x: 0, y: 32, width: 1920, height: 1048 },
                    connector: 'DP-1',
                },
                {
                    x: 1920, y: 0, width: 1280, height: 1024,
                    work: { x: 1920, y: 0, width: 1280, height: 1024 },
                    connector: 'HDMI-1',
                },
            ],
        });

        assert.deepEqual(JSON.parse(new Extension().GetMonitors()), [
            { id: 0, x: 0, y: 0, width: 1920, height: 1080, workX: 0, workY: 32, workW: 1920, workH: 1048, name: 'DP-1' },
            { id: 1, x: 1920, y: 0, width: 1280, height: 1024, workX: 1920, workY: 0, workW: 1280, workH: 1024, name: 'HDMI-1' },
        ]);
    });

    it('returns an empty name when the monitor manager has no connector', () => {
        install({
            monitors: [{ x: 0, y: 0, width: 1920, height: 1080, work: { x: 0, y: 0, width: 1920, height: 1080 } }],
        });

        assert.deepEqual(JSON.parse(new Extension().GetMonitors()), [
            { id: 0, x: 0, y: 0, width: 1920, height: 1080, workX: 0, workY: 0, workW: 1920, workH: 1080, name: '' },
        ]);
    });

    it('returns "[]" on an empty display', () => {
        install();

        assert.deepEqual(JSON.parse(new Extension().GetMonitors()), []);
    });

    it('returns one monitor when the monitor set shrinks mid-call', () => {
        install({
            monitors: [
                { x: 0, y: 0, width: 1920, height: 1080, work: { x: 0, y: 0, width: 1920, height: 1080 }, connector: 'DP-1' },
                { x: 1920, y: 0, width: 1280, height: 1024, work: { x: 1920, y: 0, width: 1280, height: 1024 }, connector: 'HDMI-1' },
            ],
            nMonitors: [2, 1],
        });

        assert.deepEqual(JSON.parse(new Extension().GetMonitors()).map(m => m.id), [0]);
    });

    it('returns two monitors when the monitor set grows mid-call', () => {
        install({
            monitors: [
                { x: 0, y: 0, width: 1920, height: 1080, work: { x: 0, y: 0, width: 1920, height: 1080 }, connector: 'DP-1' },
                { x: 1920, y: 0, width: 1280, height: 1024, work: { x: 1920, y: 0, width: 1280, height: 1024 }, connector: 'HDMI-1' },
            ],
            nMonitors: [1, 2],
        });

        assert.deepEqual(JSON.parse(new Extension().GetMonitors()).map(m => m.id), [0, 1]);
    });
});

describe('MoveResize', () => {
    // Client rect offset by (10, 10) with a 20x40 frame margin, so the re-added margins are
    // visible in the arguments.
    const framed = {
        ...editor,
        client: { x: 100, y: 200, width: 800, height: 600 },
        frame: { x: 90, y: 180, width: 820, height: 640 },
    };

    it('unmaximizes, then moves by the frame margins', () => {
        const { calls } = install({ windows: [{ ...framed, maximized: true }] });

        new Extension().MoveResize(3, 10, 20, 300, 400);

        assert.deepEqual(calls, [
            ['unmaximize', 3],
            ['move_resize_frame', 1, 0, 0, 320, 440],
        ]);
    });

    it('skips unmaximize on a tiled window', () => {
        const { calls } = install({ windows: [framed] });

        new Extension().MoveResize(3, 10, 20, 300, 400);

        assert.deepEqual(calls, [['move_resize_frame', 1, 0, 0, 320, 440]]);
    });

    it('throws UnknownWindow for a stale id and moves nothing', () => {
        const { calls } = install({ windows: [framed] });

        assert.throws(() => new Extension().MoveResize(99, 10, 20, 300, 400), error => {
            assert.equal(error.dbusErrorName, 'dev.blange.Tiler.Error.UnknownWindow');
            assert.match(error.message, /99/);
            return true;
        });
        assert.deepEqual(calls, []);
    });
});

describe('Version', () => {
    it('returns the compat version WaylandBackend.HELPER_COMPAT_VERSION expects', () => {
        install();

        assert.equal(new Extension().Version(), '1.0.0');
    });
});
