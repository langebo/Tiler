// GNOME Shell extension: the whole Wayland surface of `tiler` (docs/features/wayland-helper.md).
// Moves and resizes windows on request over the session bus; no user input, no network,
// no shell commands. Keep it small enough to be read in one sitting.

import Gio from 'gi://Gio';

const BUS_NAME = 'dev.blange.Tiler';
const OBJECT_PATH = '/dev/blange/Tiler';

// Must equal WaylandBackend.HELPER_COMPAT_VERSION; `tiler doctor` compares it.
const HELPER_COMPAT_VERSION = '1.0.0';

const DBUS_IFACE = `
<node>
   <interface name="dev.blange.Tiler">
      <method name="List">
         <arg type="s" direction="out" name="windows" />
      </method>
      <method name="GetFocused">
         <arg type="u" direction="out" name="winid" />
         <arg type="s" direction="out" name="title" />
      </method>
      <method name="GetMonitors">
         <arg type="s" direction="out" name="monitors" />
      </method>
      <method name="MoveResize">
         <arg type="u" direction="in" name="winid" />
         <arg type="i" direction="in" name="x" />
         <arg type="i" direction="in" name="y" />
         <arg type="u" direction="in" name="width" />
         <arg type="u" direction="in" name="height" />
      </method>
      <method name="Version">
         <arg type="s" direction="out" name="version" />
      </method>
   </interface>
</node>`;

export default class Extension {
    enable() {
        this._dbus = Gio.DBusExportedObject.wrapJSObject(DBUS_IFACE, this);
        this._dbus.export(Gio.DBus.session, OBJECT_PATH);
        // wrapJSObject.export only puts the object on the connection tree; the well-known
        // name has to be claimed separately.
        this._ownerId = Gio.bus_own_name(Gio.BusType.SESSION, BUS_NAME,
            Gio.BusNameOwnerFlags.NONE, null, null, null);
    }

    disable() {
        Gio.bus_unown_name(this._ownerId);
        this._dbus.flush();
        this._dbus.unexport();
        delete this._dbus;
    }

    _window_by_id(winid) {
        const actor = global.get_window_actors().find(a => a.meta_window.get_id() === winid);
        return actor ? actor.meta_window : null;
    }

    List() {
        const windows = global.get_window_actors().map(actor => {
            const win = actor.meta_window;
            const client = win.get_client_content_rect();
            return {
                id: win.get_id(),
                title: win.get_title() ?? '',
                focused: win.has_focus(),
                // Off-monitor windows report -1 and the C# side decodes uint.
                monitor: Math.max(win.get_monitor(), 0),
                x: client.x,
                y: client.y,
                width: client.width,
                height: client.height,
            };
        });
        return JSON.stringify(windows);
    }

    GetFocused() {
        const actor = global.get_window_actors().find(a => a.meta_window.has_focus());
        if (!actor)
            return [0, ''];
        return [actor.meta_window.get_id(), actor.meta_window.get_title() ?? ''];
    }

    GetMonitors() {
        const workspace = global.workspace_manager.get_active_workspace();
        // Meta.Display.get_monitor() is gone in mutter 51; the output connectors come from the
        // monitor manager, in the same order as the display's logical monitors.
        const outputs = global.backend.get_monitor_manager().get_monitors();
        const monitors = [];
        for (let i = 0; i < global.display.get_n_monitors(); i++) {
            const geometry = global.display.get_monitor_geometry(i);
            const work = workspace.get_work_area_for_monitor(i);
            monitors.push({
                id: i,
                x: geometry.x,
                y: geometry.y,
                width: geometry.width,
                height: geometry.height,
                workX: work.x,
                workY: work.y,
                workW: work.width,
                workH: work.height,
                // No window to ask for a name; the output connector is the closest stable label.
                name: outputs[i]?.get_connector() ?? '',
            });
        }
        return JSON.stringify(monitors);
    }

    MoveResize(winid, x, y, width, height) {
        const win = this._window_by_id(winid);
        if (!win) {
            // The window can close between `tiler` listing it and asking us to move it; the
            // throw is the D-Bus error reply WaylandBackend turns into ApplyFailed.
            throw Gio.DBusError.new_for_dbus_error('dev.blange.Tiler.Error.UnknownWindow',
                `window ${winid} is gone`);
        }
        // move_resize_frame is a no-op on a maximized window; unmaximize(3) clears both axes.
        if (win.maximized_horizontally || win.maximized_vertically)
            win.unmaximize(3);
        // The rectangle arrives in client-area root coords (what List reports); the mutter call
        // wants the frame, so re-add the frame margins measured from the live geometry.
        const frame = win.get_frame_rect();
        const client = win.get_client_content_rect();
        win.move_resize_frame(1,
            x - (client.x - frame.x),
            y - (client.y - frame.y),
            width + (frame.width - client.width),
            height + (frame.height - client.height));
    }

    Version() {
        return HELPER_COMPAT_VERSION;
    }
}
