using System.Text.Json.Serialization;

namespace Tiler.DBus;

[JsonSerializable(typeof(List<HelperWindow>))]
[JsonSerializable(typeof(List<HelperMonitor>))]
internal partial class DbusJsonContext : JsonSerializerContext
{
}
