using HotChocolate.Language;

namespace HotChocolate.SemanticSearch;

/// <summary>
/// Query relevance for sub-elements (arguments, input fields, enum values),
/// plus the cosine floors below which an <em>optional</em> element is dropped.
/// Keys mirror the element-embedding axis: <c>arg:Parent.field(argName)</c>,
/// <c>in:InputType.field</c>, <c>enum:EnumType.VALUE</c>.
/// </summary>
internal sealed class SliceCompaction
{
    public required Func<string, float> Relevance { get; init; }
    public float ArgFloor { get; init; } = SchemaSliceDefaults.DefaultSliceFloor;
    public float InputFloor { get; init; } = SchemaSliceDefaults.DefaultSliceFloor;
    public float EnumFloor { get; init; } = SchemaSliceDefaults.DefaultSliceFloor;
}

/// <summary>
/// Coordinate-driven schema slicer. Renders exactly the selected coordinates:
/// every object/interface/input type keeps only the fields whose
/// <c>Type.field</c> coordinate was selected. Types referenced by a kept field
/// (its return / argument types) but not themselves selected are rendered as
/// single-field stubs — mirroring the reference slicer's bare <c>type Foo</c> —
/// so the result is valid GraphQL without a transitive forward walk over the
/// whole reachable sub-graph.
///
/// When <see cref="SliceCompaction"/> is supplied, the renderer additionally
/// drops optional arguments / input fields / enum values that are not
/// query-relevant (keeping required elements and the single most-relevant enum
/// value). Dropping an optional argument can orphan the input/enum types it
/// referenced, which the reachability closure then removes — cutting tokens and
/// type count. Selected coordinates never move, so recall is unchanged.
/// </summary>
internal sealed class SchemaSliceRewriter
{
    private static readonly HashSet<string> _builtInScalars = new(StringComparer.Ordinal)
    {
        "String", "Int", "Float", "Boolean", "ID",
    };

    // Pagination arguments — kept unconditionally (with required args they cover
    // the operation-used argument coordinates), matching the reference slicer.
    private static readonly HashSet<string> _paginationArgs = new(StringComparer.Ordinal)
    {
        "first", "after", "last", "before",
    };

    private readonly Dictionary<string, HashSet<string>> _selectedByType;
    private readonly string _queryTypeName;
    private readonly string? _mutationTypeName;
    private readonly string? _subscriptionTypeName;
    private readonly SliceCompaction? _compaction;

    // Mutable per-Rewrite state.
    private readonly Dictionary<string, IDefinitionNode> _index = new(StringComparer.Ordinal);
    private readonly Dictionary<string, HashSet<string>> _render = new(StringComparer.Ordinal);
    private readonly Dictionary<string, HashSet<string>> _enumValues = new(StringComparer.Ordinal);
    private readonly HashSet<string> _included = new(StringComparer.Ordinal);
    private readonly Queue<string> _queue = new();

    public SchemaSliceRewriter(
        IReadOnlyCollection<string> selectedCoordinates,
        string queryTypeName,
        string? mutationTypeName = null,
        string? subscriptionTypeName = null,
        SliceCompaction? compaction = null)
    {
        _selectedByType = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        foreach (var coordinate in selectedCoordinates)
        {
            var dot = coordinate.IndexOf('.');
            if (dot <= 0 || dot >= coordinate.Length - 1)
            {
                continue;
            }
            var type = coordinate[..dot];
            var field = coordinate[(dot + 1)..];
            if (!_selectedByType.TryGetValue(type, out var fields))
            {
                fields = new HashSet<string>(StringComparer.Ordinal);
                _selectedByType[type] = fields;
            }
            fields.Add(field);
        }

        _queryTypeName = queryTypeName;
        _mutationTypeName = mutationTypeName;
        _subscriptionTypeName = subscriptionTypeName;
        _compaction = compaction;
    }

    public DocumentNode Rewrite(DocumentNode document)
    {
        IndexDefinitions(document);
        SeedSelectedTypes();
        ResolveReferenceClosure();
        return EmitDocument(document);
    }

    private void IndexDefinitions(DocumentNode document)
    {
        foreach (var def in document.Definitions)
        {
            switch (def)
            {
                case ObjectTypeDefinitionNode o:
                    _index[o.Name.Value] = o;
                    break;
                case InterfaceTypeDefinitionNode i:
                    _index[i.Name.Value] = i;
                    break;
                case InputObjectTypeDefinitionNode inp:
                    _index[inp.Name.Value] = inp;
                    break;
                case EnumTypeDefinitionNode e:
                    _index[e.Name.Value] = e;
                    break;
                case UnionTypeDefinitionNode u:
                    _index[u.Name.Value] = u;
                    break;
                case ScalarTypeDefinitionNode s:
                    _index[s.Name.Value] = s;
                    break;
            }
        }
    }

    /// <summary>Seed the render map with the explicitly selected fields.</summary>
    private void SeedSelectedTypes()
    {
        foreach (var (type, fields) in _selectedByType)
        {
            if (IsExcludedRoot(type) || !_index.TryGetValue(type, out var node))
            {
                continue;
            }

            switch (node)
            {
                case ObjectTypeDefinitionNode or InterfaceTypeDefinitionNode:
                    var existing = OutputFieldNames(node);
                    var keep = new HashSet<string>(StringComparer.Ordinal);
                    foreach (var f in fields)
                    {
                        if (existing.Contains(f))
                        {
                            keep.Add(f);
                        }
                    }
                    if (keep.Count > 0)
                    {
                        _render[type] = keep;
                        _included.Add(type);
                        _queue.Enqueue(type);
                    }
                    break;

                case InputObjectTypeDefinitionNode inp:
                    // Strategies never select input-field coordinates (input fields
                    // aren't edges), so this is unreachable today; kept correct for
                    // completeness — same compaction as the leaf-completed path.
                    _render[type] = SurvivingInputFieldNames(inp);
                    _included.Add(type);
                    _queue.Enqueue(type);
                    break;

                case EnumTypeDefinitionNode or ScalarTypeDefinitionNode or UnionTypeDefinitionNode:
                    EnsureIncluded(type);
                    break;
            }
        }
    }

    /// <summary>
    /// Pull in every type referenced (return / surviving-argument types) by a
    /// rendered field, leaf-completing them so the slice has no dangling
    /// references. Dropped optional arguments are skipped here, so the input /
    /// enum types they alone referenced are never pulled in.
    /// </summary>
    private void ResolveReferenceClosure()
    {
        while (_queue.Count > 0)
        {
            var typeName = _queue.Dequeue();
            if (!_render.TryGetValue(typeName, out var rendered)
                || !_index.TryGetValue(typeName, out var node))
            {
                continue;
            }

            switch (node)
            {
                case ObjectTypeDefinitionNode or InterfaceTypeDefinitionNode:
                    foreach (var field in OutputFields(node))
                    {
                        if (!rendered.Contains(field.Name.Value))
                        {
                            continue;
                        }
                        EnsureIncluded(ExtractNamedType(field.Type));
                        foreach (var arg in field.Arguments)
                        {
                            if (KeepArgument(typeName, field.Name.Value, arg))
                            {
                                EnsureIncluded(ExtractNamedType(arg.Type));
                            }
                        }
                    }
                    break;

                case InputObjectTypeDefinitionNode inp:
                    foreach (var field in inp.Fields)
                    {
                        if (rendered.Contains(field.Name.Value))
                        {
                            EnsureIncluded(ExtractNamedType(field.Type));
                        }
                    }
                    break;
            }
        }
    }

    /// <summary>
    /// Mark <paramref name="typeName"/> for inclusion, leaf-completing it if it
    /// is an object/interface/input not already rendered. Idempotent.
    /// </summary>
    private void EnsureIncluded(string typeName)
    {
        if (string.IsNullOrEmpty(typeName) || _builtInScalars.Contains(typeName))
        {
            return;
        }
        if (!_index.TryGetValue(typeName, out var node))
        {
            return;
        }

        switch (node)
        {
            case EnumTypeDefinitionNode e:
                if (_included.Add(typeName))
                {
                    _enumValues[typeName] = KeptEnumValues(e);
                }
                break;

            case ScalarTypeDefinitionNode:
                _included.Add(typeName);
                break;

            case UnionTypeDefinitionNode u:
                if (_included.Add(typeName))
                {
                    foreach (var member in u.Types)
                    {
                        EnsureIncluded(member.Name.Value);
                    }
                }
                break;

            case ObjectTypeDefinitionNode or InterfaceTypeDefinitionNode:
                if (!_render.ContainsKey(typeName))
                {
                    _render[typeName] = LeafFieldNames(node);
                    _included.Add(typeName);
                    _queue.Enqueue(typeName);
                }
                break;

            case InputObjectTypeDefinitionNode inp:
                if (!_render.ContainsKey(typeName))
                {
                    _render[typeName] = SurvivingInputFieldNames(inp);
                    _included.Add(typeName);
                    _queue.Enqueue(typeName);
                }
                break;
        }
    }

    /// <summary>
    /// A frontier type — reachable as a kept field's return type but with no
    /// coordinate of its own selected — is rendered as a <em>stub</em>: a single
    /// field, so the type is non-empty and valid while mirroring the reference
    /// slicer's bare <c>type Foo</c>. A scalar/enum field is preferred so the stub
    /// drags in no further object closure; absent one, the first field is kept
    /// (its type is then resolved via the queue).
    /// </summary>
    private HashSet<string> LeafFieldNames(IDefinitionNode node)
    {
        var stub = new HashSet<string>(StringComparer.Ordinal);
        var fields = OutputFields(node);
        if (fields.Count == 0)
        {
            return stub;
        }
        FieldDefinitionNode? chosen = null;
        foreach (var field in fields)
        {
            var returnType = ExtractNamedType(field.Type);
            if (_builtInScalars.Contains(returnType)
                || (_index.TryGetValue(returnType, out var rt)
                    && rt is EnumTypeDefinitionNode or ScalarTypeDefinitionNode))
            {
                chosen = field;
                break;
            }
        }
        stub.Add((chosen ?? fields[0]).Name.Value);
        return stub;
    }

    /// <summary>
    /// Input-object fields to keep: required (NonNull, no default) always, plus
    /// optional fields that are query-relevant. Non-relevant optional fields are
    /// dropped (they can then orphan their types out of the slice).
    /// </summary>
    private HashSet<string> SurvivingInputFieldNames(InputObjectTypeDefinitionNode node)
    {
        var kept = new HashSet<string>(StringComparer.Ordinal);
        foreach (var field in node.Fields)
        {
            if (KeepInputField(node.Name.Value, field))
            {
                kept.Add(field.Name.Value);
            }
        }
        // Never emit an empty input object.
        if (kept.Count == 0 && node.Fields.Count > 0)
        {
            kept.Add(node.Fields[0].Name.Value);
        }
        return kept;
    }

    /// <summary>
    /// Enum values to keep: those clearing the floor, plus the single
    /// most-relevant value so an enum is never empty. Without compaction, all.
    /// </summary>
    private HashSet<string> KeptEnumValues(EnumTypeDefinitionNode node)
    {
        var all = node.Values;
        var kept = new HashSet<string>(StringComparer.Ordinal);
        if (_compaction is null || all.Count == 0)
        {
            foreach (var value in all)
            {
                kept.Add(value.Name.Value);
            }
            return kept;
        }

        string? best = null;
        var bestRel = float.NegativeInfinity;
        foreach (var value in all)
        {
            var rel = _compaction.Relevance($"enum:{node.Name.Value}.{value.Name.Value}");
            if (rel >= _compaction.EnumFloor)
            {
                kept.Add(value.Name.Value);
            }
            if (rel > bestRel)
            {
                bestRel = rel;
                best = value.Name.Value;
            }
        }
        if (kept.Count == 0 && best is not null)
        {
            kept.Add(best);
        }
        return kept;
    }

    // Compaction rule for field arguments, matching the reference slicer:
    //   1. Required (NonNull, no default) arguments are ALWAYS kept.
    //   2. Pagination arguments (first / after / last / before) are always kept —
    //      with required args they cover the operation-used argument coordinates.
    //   3. Every other argument (incl. optional scalar filters) is kept only when
    //      query-relevant, scored by enum-value-propagation effective relevance.
    private bool KeepArgument(string parentType, string fieldName, InputValueDefinitionNode arg)
    {
        var named = ExtractNamedType(arg.Type);
        if (_compaction is null || IsRequired(arg) || _paginationArgs.Contains(arg.Name.Value))
        {
            return true;
        }
        return EffectiveRelevance($"arg:{parentType}.{fieldName}({arg.Name.Value})", named) >= _compaction.ArgFloor;
    }

    // Input-object fields: required always; every optional field (scalar included)
    // is kept only when query-relevant — matching the reference slicer.
    private bool KeepInputField(string inputType, InputValueDefinitionNode field)
    {
        var named = ExtractNamedType(field.Type);
        if (_compaction is null || IsRequired(field))
        {
            return true;
        }
        return EffectiveRelevance($"in:{inputType}.{field.Name.Value}", named) >= _compaction.InputFloor;
    }

    /// <summary>
    /// §7 enum-value propagation: a natural query names an enum <em>value</em>
    /// ("open issues" → <c>IssueState.OPEN</c>), not the member, so an enum-typed
    /// member inherits the best cosine among its enum's values.
    /// </summary>
    private float EffectiveRelevance(string memberKey, string namedType)
    {
        var rel = _compaction!.Relevance(memberKey);
        if (_index.TryGetValue(namedType, out var node) && node is EnumTypeDefinitionNode enumNode)
        {
            foreach (var value in enumNode.Values)
            {
                var valueRel = _compaction.Relevance($"enum:{namedType}.{value.Name.Value}");
                if (valueRel > rel)
                {
                    rel = valueRel;
                }
            }
        }
        return rel;
    }

    private static bool IsRequired(InputValueDefinitionNode value)
        => value.Type is NonNullTypeNode && value.DefaultValue is null;

    private DocumentNode EmitDocument(DocumentNode document)
    {
        var kept = new List<IDefinitionNode>();

        foreach (var def in document.Definitions)
        {
            switch (def)
            {
                case ObjectTypeDefinitionNode o when !IsExcludedRoot(o.Name.Value):
                    if (_render.TryGetValue(o.Name.Value, out var oFields))
                    {
                        var fields = EmitFields(o.Name.Value, o.Fields, oFields);
                        if (fields.Count > 0)
                        {
                            kept.Add(o
                                .WithFields(fields)
                                .WithInterfaces(FilterInterfaces(o.Interfaces)));
                        }
                    }
                    break;

                case InterfaceTypeDefinitionNode i:
                    if (_render.TryGetValue(i.Name.Value, out var iFields))
                    {
                        var fields = EmitFields(i.Name.Value, i.Fields, iFields);
                        if (fields.Count > 0)
                        {
                            kept.Add(i
                                .WithFields(fields)
                                .WithInterfaces(FilterInterfaces(i.Interfaces)));
                        }
                    }
                    break;

                case InputObjectTypeDefinitionNode inp:
                    if (_render.TryGetValue(inp.Name.Value, out var inFields))
                    {
                        var fields = inp.Fields.Where(f => inFields.Contains(f.Name.Value)).ToList();
                        if (fields.Count > 0)
                        {
                            kept.Add(inp.WithFields(fields));
                        }
                    }
                    break;

                case EnumTypeDefinitionNode e:
                    if (_included.Contains(e.Name.Value))
                    {
                        var values = _enumValues.TryGetValue(e.Name.Value, out var keptValues)
                            ? e.Values.Where(v => keptValues.Contains(v.Name.Value)).ToList()
                            : e.Values.ToList();
                        kept.Add(e.WithValues(values));
                    }
                    break;

                case UnionTypeDefinitionNode u:
                    if (_included.Contains(u.Name.Value))
                    {
                        var members = u.Types.Where(t => _included.Contains(t.Name.Value)).ToList();
                        if (members.Count > 0)
                        {
                            kept.Add(u.WithTypes(members));
                        }
                    }
                    break;

                case ScalarTypeDefinitionNode s:
                    if (_included.Contains(s.Name.Value) && !_builtInScalars.Contains(s.Name.Value))
                    {
                        kept.Add(s);
                    }
                    break;

                case SchemaDefinitionNode schemaDef:
                    var queryOps = schemaDef.OperationTypes
                        .Where(op => op.Operation == OperationType.Query)
                        .ToList();
                    if (queryOps.Count > 0)
                    {
                        kept.Add(schemaDef.WithOperationTypes(queryOps));
                    }
                    break;
            }
        }

        return document.WithDefinitions(kept);
    }

    /// <summary>
    /// Project the kept fields of an object/interface, dropping each kept field's
    /// non-surviving optional arguments (compaction). Argument survival here must
    /// match <see cref="ResolveReferenceClosure"/> so no kept argument references
    /// an un-emitted type.
    /// </summary>
    private List<FieldDefinitionNode> EmitFields(
        string typeName,
        IReadOnlyList<FieldDefinitionNode> fields,
        HashSet<string> keepNames)
    {
        var result = new List<FieldDefinitionNode>();
        foreach (var field in fields)
        {
            if (!keepNames.Contains(field.Name.Value))
            {
                continue;
            }
            if (field.Arguments.Count == 0)
            {
                result.Add(field);
                continue;
            }

            var args = field.Arguments
                .Where(a => KeepArgument(typeName, field.Name.Value, a))
                .ToList();
            result.Add(args.Count == field.Arguments.Count ? field : field.WithArguments(args));
        }
        return result;
    }

    private List<NamedTypeNode> FilterInterfaces(IReadOnlyList<NamedTypeNode> interfaces)
        => interfaces.Where(i => _included.Contains(i.Name.Value)).ToList();

    private bool IsExcludedRoot(string typeName)
    {
        if (_mutationTypeName is not null
            && string.Equals(typeName, _mutationTypeName, StringComparison.Ordinal))
        {
            return true;
        }
        if (_subscriptionTypeName is not null
            && string.Equals(typeName, _subscriptionTypeName, StringComparison.Ordinal))
        {
            return true;
        }
        return false;
    }

    private static HashSet<string> OutputFieldNames(IDefinitionNode node)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var field in OutputFields(node))
        {
            names.Add(field.Name.Value);
        }
        return names;
    }

    private static IReadOnlyList<FieldDefinitionNode> OutputFields(IDefinitionNode node)
        => node switch
        {
            ObjectTypeDefinitionNode o => o.Fields,
            InterfaceTypeDefinitionNode i => i.Fields,
            _ => [],
        };

    private static string ExtractNamedType(ITypeNode type)
        => type switch
        {
            NamedTypeNode named => named.Name.Value,
            NonNullTypeNode nonNull => ExtractNamedType(nonNull.Type),
            ListTypeNode list => ExtractNamedType(list.Type),
            _ => string.Empty,
        };
}
