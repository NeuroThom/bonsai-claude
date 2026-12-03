namespace BonsaiMcp.Bridge.Live;

/// <summary>
/// The request and response shapes of the two live tools named in <see cref="LiveProtocol"/>, shared
/// by the server hosted inside the Bonsai editor and the <c>bonsai-mcp</c> daemon that calls it. Every
/// name here is part of the wire format, so changing one breaks an editor and a daemon of different
/// versions.
/// </summary>
/// <remarks>
/// <para>
/// Both tools answer the way the Claude Code IDE servers do: the result is one JSON object serialised
/// into the single text content part of the tool result. A failure is a tool error, text in an
/// <c>isError</c> result, never a protocol error.
/// </para>
/// <para>
/// <c>getLiveWorkflow</c> takes <see cref="GetLiveWorkflowRequest.WorkflowPath"/> and answers with
/// <see cref="GetLiveWorkflowResult"/>. <c>editWorkflow</c> takes
/// <see cref="EditWorkflowRequest.Edits"/> and the rest of <see cref="EditWorkflowRequest"/>, and
/// answers with <see cref="EditWorkflowResult"/>. In both, a workflow path addresses a nested workflow
/// inside the open document, written as the dotted zero based node addresses the outline prints, and an
/// empty one means the whole document.
/// </para>
/// </remarks>
public static class LiveWorkflowContract
{
    /// <summary>
    /// The character that marks a reference to a node created earlier in the same batch of edits,
    /// written <c>$name</c> where the name is the <see cref="EditProperties.Id"/> of the creating edit.
    /// This is what lets one batch create a node and connect it, as one undo step.
    /// </summary>
    public const string AliasPrefix = "$";

    /// <summary>
    /// The opening of the error text the editor returns when an edit names a node inside an included
    /// workflow, followed by the path of that included file. The outline already marks those subtrees
    /// read only and numbers them from the included file's own root, so the vocabulary matches, and the
    /// caller can tell the user which file to open.
    /// </summary>
    public const string IncludedWorkflowRefusalPrefix = "included workflow ";

    /// <summary>True when the reference names an alias rather than a node address.</summary>
    public static bool IsAlias(string? reference)
    {
        return reference != null
            && reference.StartsWith(AliasPrefix, StringComparison.Ordinal)
            && reference.Length > AliasPrefix.Length;
    }

    /// <summary>The alias name behind a reference, the text after the prefix, or the reference itself.</summary>
    public static string AliasName(string reference)
    {
        return IsAlias(reference) ? reference.Substring(AliasPrefix.Length) : reference;
    }

    /// <summary>The parameters of <see cref="LiveProtocol.GetLiveWorkflowTool"/>.</summary>
    public static class GetLiveWorkflowRequest
    {
        /// <summary>
        /// Optional address of a nested workflow to read inside the open document. Empty, or absent,
        /// means the whole document.
        /// </summary>
        public const string WorkflowPath = "workflowPath";
    }

    /// <summary>The properties of the object <see cref="LiveProtocol.GetLiveWorkflowTool"/> answers with.</summary>
    public static class GetLiveWorkflowResult
    {
        /// <summary>The full path of the workflow the editor has open, empty for an unsaved one.</summary>
        public const string FilePath = "filePath";

        /// <summary>The file name shown in the editor title, empty for an unsaved workflow.</summary>
        public const string FileName = "fileName";

        /// <summary>True when the open workflow holds edits that are not on disk.</summary>
        public const string IsDirty = "isDirty";

        /// <summary>True while the editor is running the workflow.</summary>
        public const string IsRunning = "isRunning";

        /// <summary>True when the editor could apply an edit right now.</summary>
        public const string CanEdit = "canEdit";

        /// <summary>True when the user has left live editing switched on in the editor.</summary>
        public const string AllowEdits = "allowEdits";

        /// <summary>The address of the nested workflow the selection sits in, empty for the root graph.</summary>
        public const string SelectedWorkflowPath = "selectedWorkflowPath";

        /// <summary>The addresses of the selected nodes, an array of strings, empty when nothing is selected.</summary>
        public const string SelectedNodePaths = "selectedNodePaths";

        /// <summary>The address of the workflow this result describes, empty for the whole document.</summary>
        public const string WorkflowPath = "workflowPath";

        /// <summary>The serialised workflow, exactly what saving the document would write.</summary>
        public const string Xml = "xml";
    }

    /// <summary>The parameters of <see cref="LiveProtocol.EditWorkflowTool"/>.</summary>
    public static class EditWorkflowRequest
    {
        /// <summary>
        /// Optional address of the nested workflow the edits apply to. Empty, or absent, means the root
        /// graph of the open document.
        /// </summary>
        public const string WorkflowPath = "workflowPath";

        /// <summary>
        /// Optional boolean, false by default. True asks the editor to validate the batch and report
        /// what it would do, leaving the workflow untouched.
        /// </summary>
        public const string DryRun = "dryRun";

        /// <summary>Optional text for the undo entry the batch creates.</summary>
        public const string Description = "description";

        /// <summary>
        /// The edits to apply in order, an array of objects each carrying <see cref="EditProperties.Kind"/>
        /// and the fields that kind needs. The whole array is one undo step: either all of it applies or
        /// none of it does.
        /// </summary>
        public const string Edits = "edits";
    }

    /// <summary>The properties of the object <see cref="LiveProtocol.EditWorkflowTool"/> answers with.</summary>
    public static class EditWorkflowResult
    {
        /// <summary>How many edits were applied, a number.</summary>
        public const string Applied = "applied";

        /// <summary>An object mapping each alias created by the batch to the address of its node.</summary>
        public const string Aliases = "aliases";

        /// <summary>The addresses of the nodes the batch created, an array of strings.</summary>
        public const string Created = "created";

        /// <summary>
        /// The connections the batch asked for and did not get, an array of strings, one short
        /// sentence each naming the edit, its <see cref="EditProperties.After"/> and the reason.
        /// The editor creates the node either way, so without this the caller would believe an
        /// edge exists that does not. An editor that does not report this leaves the array out,
        /// which is why the field was added without a new <see cref="LiveProtocol.ProtocolVersion"/>.
        /// </summary>
        public const string Unconnected = "unconnected";

        /// <summary>True when the batch was validated and nothing was changed.</summary>
        public const string DryRun = "dryRun";

        /// <summary>The address of the workflow the edits applied to, empty for the root graph.</summary>
        public const string WorkflowPath = "workflowPath";

        /// <summary>The serialised workflow as it stands after the batch, so the caller can outline it.</summary>
        public const string Xml = "xml";
    }

    /// <summary>The value of <see cref="EditProperties.Kind"/>, one per kind of edit.</summary>
    public static class EditKinds
    {
        /// <summary>Adds an operator node. Needs <see cref="EditProperties.Operator"/>.</summary>
        public const string CreateNode = "createNode";

        /// <summary>Adds an <c>IncludeWorkflow</c> node. Needs <see cref="EditProperties.Path"/>.</summary>
        public const string CreateInclude = "createInclude";

        /// <summary>Adds a subject source or sink. Needs <see cref="EditProperties.Name"/>.</summary>
        public const string CreateSubject = "createSubject";

        /// <summary>Links one node to another. Needs <see cref="EditProperties.From"/> and <see cref="EditProperties.To"/>.</summary>
        public const string Connect = "connect";

        /// <summary>Removes a link. Needs <see cref="EditProperties.From"/> and <see cref="EditProperties.To"/>.</summary>
        public const string Disconnect = "disconnect";

        /// <summary>Removes a node. Needs <see cref="EditProperties.Target"/>.</summary>
        public const string Delete = "delete";

        /// <summary>
        /// Sets one property of a node. Needs <see cref="EditProperties.Target"/>,
        /// <see cref="EditProperties.Name"/> and <see cref="EditProperties.Value"/>.
        /// </summary>
        public const string SetProperty = "setProperty";

        /// <summary>Wraps nodes in a nested workflow. Needs <see cref="EditProperties.Targets"/>.</summary>
        public const string Group = "group";

        /// <summary>Inlines the contents of a group. Needs <see cref="EditProperties.Target"/>.</summary>
        public const string Ungroup = "ungroup";

        /// <summary>Enables a disabled node. Needs <see cref="EditProperties.Target"/>.</summary>
        public const string Enable = "enable";

        /// <summary>Disables a node. Needs <see cref="EditProperties.Target"/>.</summary>
        public const string Disable = "disable";

        /// <summary>
        /// Saves a group node as <c>Extensions\name.bonsai</c> in the project and replaces the group
        /// with an <c>IncludeWorkflow</c> node for that file, the way the editor's save as extension
        /// command does. Needs <see cref="EditProperties.Target"/> and <see cref="EditProperties.Name"/>,
        /// and takes <see cref="EditProperties.Overwrite"/>. An editor that predates this kind refuses it
        /// with a message naming the kind, which is why it was added without a new
        /// <see cref="LiveProtocol.ProtocolVersion"/>.
        /// </summary>
        public const string SaveAsWorkflow = "saveAsWorkflow";

        /// <summary>Every kind, in the order they are documented to the model.</summary>
        public static readonly string[] All =
        [
            CreateNode,
            CreateInclude,
            CreateSubject,
            Connect,
            Disconnect,
            Delete,
            SetProperty,
            Group,
            Ungroup,
            Enable,
            Disable,
            SaveAsWorkflow,
        ];
    }

    /// <summary>The fields of one entry of <see cref="EditWorkflowRequest.Edits"/>.</summary>
    public static class EditProperties
    {
        /// <summary>Which edit this is, one of <see cref="EditKinds.All"/>. Always required.</summary>
        public const string Kind = "kind";

        /// <summary>The operator to add, named as the operator catalogue names it.</summary>
        public const string Operator = "operator";

        /// <summary>An alias for the node this edit creates, referenced later in the batch as <c>$id</c>.</summary>
        public const string Id = "id";

        /// <summary>
        /// The node a created node is connected from, an address or an alias. This is the connection the
        /// editor makes when a node is dropped after the selected one.
        /// </summary>
        public const string After = "after";

        /// <summary>
        /// With <see cref="After"/>, true starts a branch from that node instead of inserting the new
        /// node into its chain.
        /// </summary>
        public const string Branch = "branch";

        /// <summary>The workflow an <c>IncludeWorkflow</c> node points at.</summary>
        public const string Path = "path";

        /// <summary>
        /// A subject name, a property name, the name to give a group or the file name to save a group
        /// as, depending on the kind.
        /// </summary>
        public const string Name = "name";

        /// <summary>
        /// With <see cref="EditKinds.SaveAsWorkflow"/>, true replaces a file of the same name that
        /// already exists. False by default, which refuses the edit instead.
        /// </summary>
        public const string Overwrite = "overwrite";

        /// <summary>Which end of a subject to create, one of <see cref="SubjectModes"/>.</summary>
        public const string Mode = "mode";

        /// <summary>The source end of a link, an address or an alias.</summary>
        public const string From = "from";

        /// <summary>The target end of a link, an address or an alias.</summary>
        public const string To = "to";

        /// <summary>The node an edit acts on, an address or an alias.</summary>
        public const string Target = "target";

        /// <summary>The nodes a group edit wraps, an array of addresses or aliases.</summary>
        public const string Targets = "targets";

        /// <summary>
        /// The new value of a property, written as text. The editor converts it through the property's
        /// own type converter, the one the editor's property grid uses.
        /// </summary>
        public const string Value = "value";
    }

    /// <summary>The values of <see cref="EditProperties.Mode"/> on a <see cref="EditKinds.CreateSubject"/> edit.</summary>
    public static class SubjectModes
    {
        /// <summary>A source that reads the subject, the default.</summary>
        public const string Subscribe = "subscribe";

        /// <summary>A sink that writes to the subject.</summary>
        public const string Multicast = "multicast";
    }
}
