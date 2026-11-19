using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using BonsaiMcp.Bridge.Live;
using BonsaiMcp.Bridge.Mcp;

namespace Bonsai.ClaudeCode
{
    /// <summary>
    /// Provides the live workflow tools served beside the Claude Code IDE protocol, on the route
    /// named by <see cref="LiveProtocol.RoutePath"/>. These tools are called by the
    /// <c>bonsai-mcp</c> daemon rather than by the command line interface, which is why they are
    /// kept off the root route, and their names and result shapes are fixed by
    /// <see cref="LiveWorkflowContract"/>.
    /// </summary>
    static class LiveWorkflowTools
    {
        const string GetSchema = @"{""type"":""object"",""properties"":{" +
            @"""" + LiveWorkflowContract.GetLiveWorkflowRequest.WorkflowPath + @""":{""type"":""string""," +
            @"""description"":""Dotted zero based address of a nested workflow to read; omit for the whole document.""}" +
            @"},""additionalProperties"":false}";

        const string EditSchema = @"{""type"":""object"",""required"":[""edits""],""properties"":{" +
            @"""" + LiveWorkflowContract.EditWorkflowRequest.WorkflowPath + @""":{""type"":""string""," +
            @"""description"":""Dotted zero based address of the nested workflow to edit; omit for the root graph.""}," +
            @"""" + LiveWorkflowContract.EditWorkflowRequest.DryRun + @""":{""type"":""boolean""," +
            @"""description"":""Apply the batch, report what it did and then undo it, leaving the workflow untouched. " +
            @"The preview comes from the editor itself, so the canvas redraws for a moment while it is made.""}," +
            @"""" + LiveWorkflowContract.EditWorkflowRequest.Description + @""":{""type"":""string""," +
            @"""description"":""Text of the undo entry the batch creates.""}," +
            @"""" + LiveWorkflowContract.EditWorkflowRequest.Edits + @""":{""type"":""array"",""minItems"":1," +
            @"""description"":""The edits to apply in order, as one undo step.""," +
            @"""items"":{""type"":""object"",""required"":[""kind""]}}" +
            @"},""additionalProperties"":false}";

        /// <summary>
        /// Creates the live workflow tools over the specified editor service.
        /// </summary>
        /// <param name="service">The service applying the calls to the open workflow.</param>
        /// <returns>The list of tool definitions.</returns>
        public static IReadOnlyList<ToolDefinition> Create(LiveWorkflowService service)
        {
            if (service == null)
            {
                throw new ArgumentNullException(nameof(service));
            }

            return new List<ToolDefinition>
            {
                new ToolDefinition
                {
                    Name = LiveProtocol.GetLiveWorkflowTool,
                    Description = "Get the workflow open in this Bonsai editor, unsaved edits included.",
                    InputSchemaJson = GetSchema,
                    Handler = (arguments, cancellationToken) => Task.FromResult(service.GetWorkflow(arguments)),
                },
                new ToolDefinition
                {
                    Name = LiveProtocol.EditWorkflowTool,
                    Description = "Change the workflow open in this Bonsai editor, as a single undo step.",
                    InputSchemaJson = EditSchema,
                    Handler = (arguments, cancellationToken) => Task.FromResult(service.EditWorkflow(arguments)),
                },
            };
        }
    }
}
