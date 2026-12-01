// Stand-in for GJS's `gi://Gio`, loaded by `_gio-hooks.mjs`. Only the member a tested handler
// reaches: MoveResize's unknown-window error. enable()/disable() are not under test.
export default {
    DBusError: {
        new_for_dbus_error: (name, message) => ({ dbusErrorName: name, message }),
    },
};
