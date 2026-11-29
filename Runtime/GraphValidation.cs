using System;
using System.Collections.Generic;

namespace Lumerith.GroupGraph
{
    public sealed class GraphIssue
    {
        public string Code { get; }
        public string Message { get; }
        public GraphIssue(string code, string message) { Code = code; Message = message; }
    }

    /// <summary>Checks serialized graph structure without altering authored data or imposing business connection rules.</summary>
    public static class GraphValidation
    {
        public static IReadOnlyList<GraphIssue> Validate(GraphDocument graph)
        {
            if (graph == null) throw new ArgumentNullException(nameof(graph));
            var issues = new List<GraphIssue>();
            var nodes = new Dictionary<string, NodeData>(StringComparer.Ordinal);
            var duplicateIds = new HashSet<string>(StringComparer.Ordinal);
            var ports = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
            var inputs = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
            for (int i = 0; i < graph.Nodes.Count; i++)
            {
                var node = graph.Nodes[i];
                if (node == null) { issues.Add(new GraphIssue("node.missing", $"Node at index {i} is missing its type or data.")); continue; }
                if (string.IsNullOrWhiteSpace(node.Id)) { issues.Add(new GraphIssue("node.id.empty", $"Node at index {i} has no ID.")); continue; }
                if (nodes.ContainsKey(node.Id)) { duplicateIds.Add(node.Id); issues.Add(new GraphIssue("node.id.duplicate", $"Node ID '{node.Id}' is duplicated.")); continue; }
                nodes.Add(node.Id, node);
                var names = new HashSet<string>(StringComparer.Ordinal);
                try
                {
                    var outputPorts = node.OutputSlots;
                    if (outputPorts == null) issues.Add(new GraphIssue("port.list.null", $"Node '{node.Id}' returned a null output port list."));
                    else foreach (var port in outputPorts)
                    {
                        if (port == null || string.IsNullOrWhiteSpace(port.Id)) issues.Add(new GraphIssue("port.id.empty", $"Node '{node.Id}' has an empty output port ID."));
                        else if (!names.Add(port.Id)) issues.Add(new GraphIssue("port.id.duplicate", $"Node '{node.Id}' has duplicate output port '{port.Id}'."));
                    }
                }
                catch (Exception exception) { issues.Add(new GraphIssue("port.enumeration.failed", $"Node '{node.Id}' output ports failed: {exception.Message}")); }
                ports.Add(node.Id, names);
                var inputNames = new HashSet<string>(StringComparer.Ordinal);
                try
                {
                    var inputSlots = node.InputSlots;
                    if (inputSlots == null) issues.Add(new GraphIssue("port.list.null", $"Node '{node.Id}' returned a null input port list."));
                    else foreach (var slot in inputSlots)
                    {
                        if (slot == null || string.IsNullOrWhiteSpace(slot.Id)) issues.Add(new GraphIssue("port.id.empty", $"Node '{node.Id}' has an empty input port ID."));
                        else if (!inputNames.Add(slot.Id)) issues.Add(new GraphIssue("port.id.duplicate", $"Node '{node.Id}' has duplicate input port '{slot.Id}'."));
                    }
                }
                catch (Exception exception) { issues.Add(new GraphIssue("port.enumeration.failed", $"Node '{node.Id}' input ports failed: {exception.Message}")); }
                inputs.Add(node.Id, inputNames);
            }
            var edges = new HashSet<(string, string, string, string)>();
            for (int i = 0; i < graph.Edges.Count; i++)
            {
                var edge = graph.Edges[i];
                if (edge == null) { issues.Add(new GraphIssue("edge.missing", $"Edge at index {i} is missing.")); continue; }
                if (string.IsNullOrWhiteSpace(edge.SourceId) || !nodes.ContainsKey(edge.SourceId) || duplicateIds.Contains(edge.SourceId))
                    issues.Add(new GraphIssue("edge.source.invalid", $"Edge at index {i} has a missing or ambiguous source node."));
                else if (string.IsNullOrWhiteSpace(edge.Port) || !ports[edge.SourceId].Contains(edge.Port))
                    issues.Add(new GraphIssue("edge.port.invalid", $"Edge at index {i} refers to an unavailable output port '{edge.Port}'."));
                if (string.IsNullOrWhiteSpace(edge.TargetId) || !nodes.ContainsKey(edge.TargetId) || duplicateIds.Contains(edge.TargetId))
                    issues.Add(new GraphIssue("edge.target.invalid", $"Edge at index {i} has a missing or ambiguous target node."));
                else if (!inputs[edge.TargetId].Contains(edge.TargetPort))
                    issues.Add(new GraphIssue("edge.input.invalid", $"Edge at index {i} refers to an unavailable input port '{edge.TargetPort}'."));
                if (!edges.Add((edge.SourceId, edge.Port, edge.TargetId, edge.TargetPort))) issues.Add(new GraphIssue("edge.duplicate", $"Edge at index {i} is duplicated."));
            }
            return issues;
        }
    }
}
