// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

#if !NETCOREAPP

using Jsonite;

using Microsoft.Testing.Platform.Resources;

namespace Microsoft.Testing.Platform.Configurations;

internal sealed class JsonConfigurationFileParser
{
    public static readonly string KeyDelimiter = ":";

    private readonly Dictionary<string, string?> _singleValueData = [with(StringComparer.OrdinalIgnoreCase)];
    private readonly Dictionary<string, string?> _propertyToAllChildren = [with(StringComparer.OrdinalIgnoreCase)];
    private readonly Stack<string> _paths = new();
    private readonly JsonSettings _settings = new()
    {
        AllowComments = true,
        AllowTrailingCommas = true,
        Reflector = new RejectDuplicatePropertiesReflector(),
    };

    private JsonConfigurationFileParser()
    {
    }

    public static (Dictionary<string, string?> SingleValueData, Dictionary<string, string?> PropertyToAllChildren) Parse(Stream input)
        => new JsonConfigurationFileParser().ParseStream(input);

    private (Dictionary<string, string?> SingleValueData, Dictionary<string, string?> PropertyToAllChildren) ParseStream(Stream input)
    {
        using StreamReader reader = new(input);
        var doc = (JsonObject)Json.DeserializeDocument(reader, _settings);
        if (doc is not null)
        {
            VisitObjectElement(doc);
            return (_singleValueData, _propertyToAllChildren);
        }

        throw new FormatException(string.Format(CultureInfo.InvariantCulture, PlatformResources.JsonConfigurationFileParserTopLevelElementIsNotAnObjectErrorMessage, "null"));
    }

    private void VisitObjectElement(JsonObject obj)
    {
        bool isEmpty = true;
        foreach (KeyValuePair<string, object?> property in obj)
        {
            isEmpty = false;
            EnterContext(property.Key);
            SavePropertyToAllChildren(property.Value);
            VisitValue(property.Value);
            ExitContext();
        }

        SetNullIfElementIsEmpty(isEmpty);
    }

    private void SavePropertyToAllChildren(object? property)
    {
        string key = _paths.Peek();
        if (_propertyToAllChildren.ContainsKey(key))
        {
            throw new FormatException(string.Format(CultureInfo.InvariantCulture, PlatformResources.JsonConfigurationFileParserDuplicateKeyErrorMessage, key));
        }

        _propertyToAllChildren[key] = Json.Serialize(property, _settings);
    }

    private void VisitArrayElement(JsonArray array)
    {
        int index = 0;

        foreach (object arrayElement in array)
        {
            EnterContext(index.ToString(CultureInfo.InvariantCulture));

            // A JSON null array element flattens to the literal "null" placeholder string in
            // _singleValueData (see VisitValue), so the flattened value alone cannot tell a real "null"
            // string scalar apart from an actual null element. Array elements have no name (unlike object
            // properties), so record the null element's raw JSON text separately, mirroring
            // SavePropertyToAllChildren, to give callers the token-kind information needed to reject it.
            // Non-null elements need no such marker: their flattened string already unambiguously
            // distinguishes them from a null placeholder.
            if (arrayElement is null)
            {
                SavePropertyToAllChildren(arrayElement);
            }

            VisitValue(arrayElement);
            ExitContext();
            index++;
        }

        SetNullIfElementIsEmpty(isEmpty: index == 0);
    }

    private void SetNullIfElementIsEmpty(bool isEmpty)
    {
        if (isEmpty && _paths.Count > 0)
        {
            _singleValueData[_paths.Peek()] = null;
        }
    }

    private void VisitValue(object? value)
    {
        RoslynDebug.Assert(_paths.Count > 0, "We should have at least one path");

        switch (value)
        {
            case JsonObject:
                VisitObjectElement((JsonObject)value);
                break;

            case JsonArray:
                VisitArrayElement((JsonArray)value);
                break;

            default:
                string key = _paths.Peek();
                if (_singleValueData.ContainsKey(key))
                {
                    throw new FormatException(string.Format(CultureInfo.InvariantCulture, PlatformResources.JsonConfigurationFileParserDuplicateKeyErrorMessage, key));
                }

                // Adapt to the System.Text.Json serialization outcome
                _singleValueData[key] = value is bool boolean
                    ? CultureInfo.InvariantCulture.TextInfo.ToTitleCase(boolean.ToString())
                    : value is string stringValue ? stringValue.Trim('\"') : Json.Serialize(value, _settings);

                break;
        }
    }

    private void EnterContext(string context) =>
        _paths.Push(_paths.Count > 0 ?
            _paths.Peek() + KeyDelimiter + context :
            context);

    private void ExitContext() => _paths.Pop();

    /// <summary>
    /// A Jsonite reflector that rejects duplicate property names instead of silently keeping the last value,
    /// like the System.Text.Json based parser does. The error reports the flattened key, e.g. "outer:name".
    /// </summary>
    private sealed class RejectDuplicatePropertiesReflector : IJsonReflector
    {
        private static readonly JsonReflectorDefault Default = JsonReflectorDefault.Instance;

        // The objects and arrays being visited, with their flattened path. Each parser instance owns its
        // own reflector, so this state never spans parses.
        private readonly Stack<(object Container, string Path)> _containers = new();
        private string _pendingMember = string.Empty;

        public void Initialize(JsonSettings settings)
        {
            _containers.Clear();
            Default.Initialize(settings);
        }

        public object OnDeserializeEnterObject(object obj, Type expectedType, out object objectContext)
        {
            object result = Default.OnDeserializeEnterObject(obj, expectedType, out objectContext);
            EnterContainer(result);
            return result;
        }

        public object OnDeserializeEnterArray(object obj, Type expectedType, out Type expectedArrayTypeItem, out object arrayContext)
        {
            object result = Default.OnDeserializeEnterArray(obj, expectedType, out expectedArrayTypeItem, out arrayContext);
            EnterContainer(result);
            return result;
        }

        public object OnDeserializeExitObject(object objectContext, object obj)
        {
            _containers.Pop();
            return Default.OnDeserializeExitObject(objectContext, obj);
        }

        public object OnDeserializeExitArray(object arrayContext, object obj)
        {
            _containers.Pop();
            return Default.OnDeserializeExitArray(arrayContext, obj);
        }

        public void OnDeserializeAddArrayItem(object arrayContext, object array, int index, object value) =>
            Default.OnDeserializeAddArrayItem(arrayContext, array, index, value);

        public void OnDeserializePrepareMemberForObject(object objectContext, object obj, string member, out Type memberType, out object memberContext, out object existingMemberValue)
        {
            _pendingMember = member;
            Default.OnDeserializePrepareMemberForObject(objectContext, obj, member, out memberType, out memberContext, out existingMemberValue);
        }

        public void OnDeserializeSetObjectMember(object objectContext, object obj, object memberContext, object value)
        {
            string memberName = (string)memberContext;
            if (((IDictionary<string, object>)obj).ContainsKey(memberName))
            {
                throw new FormatException(string.Format(CultureInfo.InvariantCulture, PlatformResources.JsonConfigurationFileParserDuplicateKeyErrorMessage, JoinPath(_containers.Peek().Path, memberName)));
            }

            Default.OnDeserializeSetObjectMember(objectContext, obj, memberContext, value);
        }

        public void OnDeserializeRaiseParsingError(int offset, int line, int column, string message, Exception inner) =>
            Default.OnDeserializeRaiseParsingError(offset, line, column, message, inner);

        public JsonObjectType OnSerializeGetObjectType(object obj, Type type, out object objectContext) =>
            Default.OnSerializeGetObjectType(obj, type, out objectContext);

        public IEnumerable<KeyValuePair<string, object>> OnSerializeGetObjectMembers(object objectContext, object obj) =>
            Default.OnSerializeGetObjectMembers(objectContext, obj);

        public IEnumerable OnSerializeGetArrayItems(object objectContext, object array) =>
            Default.OnSerializeGetArrayItems(objectContext, array);

        // Records the path of an object or array entered as the value of the pending member or, when the
        // enclosing container is an array, as its next item (items are added once they are fully parsed).
        private void EnterContainer(object container)
        {
            string path = string.Empty;
            if (_containers.Count > 0)
            {
                (object parent, string parentPath) = _containers.Peek();
                path = parent is IList array
                    ? JoinPath(parentPath, array.Count.ToString(CultureInfo.InvariantCulture))
                    : JoinPath(parentPath, _pendingMember);
            }

            _containers.Push((container, path));
        }

        private static string JoinPath(string parentPath, string name) =>
            parentPath.Length == 0 ? name : parentPath + KeyDelimiter + name;
    }
}

#endif
