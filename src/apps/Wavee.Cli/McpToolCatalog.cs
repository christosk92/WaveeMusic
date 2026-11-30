using System.Runtime.Versioning;
using System.Text.Json;
using System.Text.Json.Nodes;
using ModelContextProtocol.Protocol;
using Wavee.Sdk.Host;

namespace Wavee.Cli;

[SupportedOSPlatform("windows")]
internal static class McpToolCatalog
{
    internal sealed class Rule(string name, string guidance, bool readOnly)
    {
        internal readonly HostOperation[] Operations = HostOperations.All.Where(op => op.Mcp == name).ToArray();
        internal string Name => name;

        private bool HasActions => Operations.Length > 1;

        private string Action(HostOperation op)
        {
            int dot = op.Method.IndexOf('.');
            if (op.Method == "rules.repair_preview") return "repair";
            return name is "wavee_preview" or "wavee_submit" ? op.Method[..dot] : op.Method[(dot + 1)..];
        }

        private IEnumerable<HostArgument> InputArgs(HostOperation operation) =>
            operation.Arguments.Where(arg => arg.Name != "target" || operation.Target != "this_device");

        private string DisplayArg(HostArgument argument) => name switch
        {
            "wavee_changes" when argument.Name == "waitMs" => "waitSeconds",
            "wavee_preview" when argument.Name == "action" => "edit",
            _ => argument.Name,
        };

        internal Tool? Describe(HashSet<string> granted)
        {
            var visible = Operations.Where(op => granted.Contains(op.Method)).ToArray();
            if (visible.Length == 0) return null;

            var properties = new JsonObject();
            var required = new JsonArray();
            if (HasActions)
            {
                properties["action"] = new JsonObject { ["type"] = "string", ["enum"] = HostOperations.StringsArray(visible.Select(Action)) };
                required.Add((JsonNode?)JsonValue.Create("action"));
            }

            var supplied = visible.SelectMany(InputArgs).GroupBy(arg => arg.Name);
            foreach (var arguments in supplied)
            {
                var first = arguments.First();
                string field = DisplayArg(first);
                if (field == "waitSeconds")
                {
                    properties[field] = new JsonObject { ["type"] = "integer", ["minimum"] = 0, ["maximum"] = 50 };
                    continue;
                }

                var types = arguments.Select(arg => arg.Type).Distinct(StringComparer.Ordinal).ToArray();
                properties[field] = types.Length == 1 ? HostOperations.ArgumentSchema(first)
                    : new JsonObject { ["type"] = HostOperations.StringsArray(types) };
                if (arguments.Count(arg => arg.Required) == visible.Length) required.Add((JsonNode?)JsonValue.Create(field));
            }

            string description = guidance + " " + string.Join(' ', visible.Select(op =>
                Action(op) + " â€” " + op.Summary + RequiredText(op)));

            var input = new JsonObject
            {
                ["type"] = "object",
                ["properties"] = properties,
                ["required"] = required,
                ["additionalProperties"] = false,
            };
            var output = HostOperations.ResultSchema(visible[0]);
            if (visible.Length > 1)
                output["x-variants"] = HostOperations.StringsArray(visible.SelectMany(op => op.Results).Distinct(StringComparer.Ordinal));

            return new Tool
            {
                Name = name,
                Description = description,
                InputSchema = WaveeMcp.AsElement(input.ToJsonString()),
                OutputSchema = WaveeMcp.AsElement(output.ToJsonString()),
                Annotations = new ToolAnnotations
                {
                    ReadOnlyHint = readOnly,
                    DestructiveHint = readOnly ? null : name == "wavee_submit",
                    IdempotentHint = readOnly ? null : true,
                    OpenWorldHint = false,
                },
            };
        }

        private string RequiredText(HostOperation operation)
        {
            var required = InputArgs(operation).Where(arg => arg.Required).Select(DisplayArg).ToArray();
            return required.Length == 0 ? "" : " Required: " + string.Join(", ", required) + ".";
        }

        internal bool Resolve(IDictionary<string, JsonElement>? raw, out HostOperation? operation, out JsonObject args, out string? invalid)
        {
            args = new JsonObject();
            if (raw is not null)
                foreach (var (key, value) in raw) args[key] = JsonNode.Parse(value.GetRawText());

            string? action = HostWire.String(args, "action");
            operation = HasActions ? Operations.FirstOrDefault(op => Action(op) == action) : Operations.FirstOrDefault();
            if (operation is null)
            {
                invalid = "Supply an available action.";
                return false;
            }
            if (HasActions) args.Remove("action");
            if (operation.Method == "library.preview" && args.TryGetPropertyValue("edit", out var edit))
            {
                args.Remove("edit");
                args["action"] = edit;
            }
            if (operation.Target == "this_device")
            {
                if (args.ContainsKey("target"))
                {
                    invalid = "The tool always targets this device. Remove the target argument.";
                    return false;
                }
                args["target"] = "this_device";
            }
            if (name == "wavee_changes")
            {
                if (args.ContainsKey("waitMs"))
                {
                    invalid = "Use waitSeconds with this tool.";
                    return false;
                }
                if (args.TryGetPropertyValue("waitSeconds", out _))
                {
                    if (HostWire.Integer(args, "waitSeconds") is not (>= 0 and <= 50))
                    {
                        invalid = "waitSeconds must be an integer from 0 to 50.";
                        return false;
                    }
                    args["waitMs"] = HostWire.Integer(args, "waitSeconds")!.Value * 1000;
                    args.Remove("waitSeconds");
                }
            }

            invalid = HostOperations.InvalidArgument(operation, args);
            return invalid is null;
        }
    }

    private static readonly Rule[] Rules =
    [
        new("wavee_read", "Read a Wavee state URI, including wavee://state/playback, wavee://state/output and wavee://state/queue.", true),
        new("wavee_changes", "Read changes after a saved cursor. Use waitSeconds to wait for the next committed update.", true),
        new("wavee_search", "Find Wavee handles. Use resolve for a name or shortcut such as daylist.", true),
        new("wavee_artwork", "Read one item's artwork as an image for clients that cannot load its HTTPS artwork URL. " +
            "Pass an entity handle from playback, queue or search data, and optionally size: the wanted edge in pixels, up to 300.", true),
        new("wavee_preview", "Preview a library edit or automation without applying it. Pick action library with an edit, rules with a template, or repair for a managed destination.", true),
        new("wavee_playback", "Control playback on this device using the latest controlRevision from playback data, or the output revision for volume. Play accepts exactly one handle or link.", false),
        new("wavee_queue", "Edit the user queue against the latest queue revision. Append preserves input order.", false),
        new("wavee_submit", "Submit a preview for local human approval. Use the same mutation ID to retry that submission. This tool cannot approve its request.", false),
        new("wavee_rules", "Pause, resume, stop or reconcile an approved rule under its current revision.", false),
        new("wavee_open", "Show Wavee or hand off a headless session to the desktop app.", false),
    ];

    internal static Rule? Find(string? name) => Array.Find(Rules, rule => rule.Name == name);

    internal static IList<Tool> Describe(HashSet<string> granted)
    {
        var tools = new List<Tool>();
        foreach (var rule in Rules)
            if (rule.Describe(granted) is { } tool) tools.Add(tool);
        return tools;
    }
}
