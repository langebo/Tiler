// Every mutter/Meta symbol extension.js touches, in one file: a mutter API change edits this
// stub and the scenario literals, nothing else.

const rect = ({ x, y, width, height }) => ({ x, y, width, height });

function makeWindow(window, calls) {
    return {
        get_id: () => window.id,
        // null stays null: the handlers map it with `?? ''`.
        get_title: () => window.title,
        has_focus: () => window.focused ?? false,
        get_monitor: () => window.monitor ?? 0,
        get_client_content_rect: () => rect(window.client),
        get_frame_rect: () => rect(window.frame ?? window.client),
        maximized_horizontally: window.maximized ?? false,
        maximized_vertically: window.maximized ?? false,
        unmaximize: axes => calls.push(['unmaximize', axes]),
        move_resize_frame: (...args) => calls.push(['move_resize_frame', ...args]),
    };
}

// windows: { id, title, focused, monitor, client, frame, maximized }
// monitors: { x, y, width, height, work, connector }
// nMonitors: scripted get_n_monitors() replies, last one repeating — for a monitor set that
// changes between the bound check and the geometry read.
export function makeGlobal({ windows = [], monitors = [], nMonitors } = {}) {
    const calls = [];
    const actors = windows.map(window => ({ meta_window: makeWindow(window, calls) }));
    const counts = nMonitors ?? [monitors.length];
    let nextCount = 0;

    const global = {
        get_window_actors: () => actors,
        workspace_manager: {
            get_active_workspace: () => ({
                get_work_area_for_monitor: i => rect(monitors[i].work),
            }),
        },
        backend: {
            get_monitor_manager: () => ({
                get_monitors: () => monitors.map(m => ({ get_connector: () => m.connector })),
            }),
        },
        display: {
            get_n_monitors: () => counts[Math.min(nextCount++, counts.length - 1)],
            get_monitor_geometry: i => rect(monitors[i]),
        },
    };

    return { global, calls };
}
