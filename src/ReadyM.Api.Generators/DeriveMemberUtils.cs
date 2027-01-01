using System;
using System.Collections.Generic;
using Microsoft.CodeAnalysis;

namespace ReadyM.Api.Generators;

internal static class DeriveMemberUtils
{
    internal static void ExtendTargetInfo(DeriveTargetInfo targetInfo, IReadOnlyList<AttributeData>? fieldAttributes)
    {
        if (fieldAttributes == null)
            return;
        
        foreach (var fieldAttribute in fieldAttributes)
        {
            if (fieldAttribute.AttributeClass?.Name != "CppNativeFieldTypeFor" && fieldAttribute.AttributeClass?.Name != "CppNativeFieldTypeForAttribute")
                continue;
            
            var forField = AttributeUtils.GetAttributeValue<string?>(fieldAttribute, "forField", null);
            if (string.IsNullOrEmpty(forField))
                continue;
            
            foreach (var member in targetInfo.Members)
            {
                if (member.Name == forField)
                    goto end;
            }
            
            var fieldType = AttributeUtils.GetAttributeValue<ITypeSymbol?>(fieldAttribute, "fieldType", null);
            if (fieldType == null)
            {
                targetInfo.AddError($"Field attribute '{fieldAttribute.AttributeClass?.Name}' is missing the required 'fieldType' argument.");
                continue;
            }

            var readOnly = AttributeUtils.GetAttributeValue<bool>(fieldAttribute, "readOnly", false);
            
            targetInfo.AddMember(new DeriveMemberInfo(
                symbol: new DummySymbol(forField!, targetInfo.Symbol, null, Accessibility.Private),
                name: forField!,
                type: fieldType,
                order: 99999,
                readOnly: readOnly,
                errors: []));
            
            end: {}
        }
    }

    internal static DeriveMemberModel[] GetMemberModelList(
        DeriveTargetInfo targetInfo,
        IReadOnlyList<AttributeData>? fieldAttributes)
    {
        var members = new DeriveMemberModel[targetInfo.Members.Count];

        for (var i = 0; i < targetInfo.Members.Count; i++)
        {
            var memberModel = GetMemberModel(targetInfo.Members[i], i, fieldAttributes);
            members[i] = memberModel;
        }

        return members;
    }
    
    private static DeriveMemberModel GetMemberModel(
        DeriveMemberInfo memberInfo,
        int index,
        IReadOnlyList<AttributeData>? fieldAttributes)
    {
        var generatedPropertyName = GetGeneratedPropertyName(memberInfo.Name);
        var skipAccessors =
            AttributeUtils.HasAttribute(memberInfo.Symbol, "SkipNativeAccessMethodsAttribute") ||
            HasFieldAttribute(fieldAttributes, memberInfo.Name, "SkipNativeAccessMethodsForAttribute");
        var boolAccessors =
            AttributeUtils.HasAttribute(memberInfo.Symbol, "BoolNativeAccessMethodsAttribute") ||
            HasFieldAttribute(fieldAttributes, memberInfo.Name, "BoolNativeAccessMethodsForAttribute");
        var settings = new DeriveAccessorMemberSettings(
            skipAccessors: skipAccessors,
            boolAccessors: boolAccessors);

        var cppSettings = GetCppSettings(memberInfo, fieldAttributes);
        var quantization = DeriveQuantization.Read(memberInfo.Symbol, out var quantizationAttributeCount);
        
        return new DeriveMemberModel(
            source: memberInfo, 
            generatedPropertyName: generatedPropertyName,
            maskIndex: index,
            accessorSettings: settings,
            cppSettings: cppSettings,
            interned: AttributeUtils.HasAttribute(memberInfo.Symbol, "InternedAttribute"),
            quantization: quantization,
            quantizationAttributeCount: quantizationAttributeCount);
    }
    
    private static DeriveMemberCppSettings GetCppSettings(
        DeriveMemberInfo memberInfo,
        IReadOnlyList<AttributeData>? fieldAttributes)
    {
        var cppTypeName = AttributeUtils.GetAttribute<string?>(memberInfo.Symbol, "CppNativeFieldTypeAttribute", "cppTypeName", null)
            ?? GetFieldAttribute<string?>(fieldAttributes, memberInfo.Name, "CppNativeFieldTypeForAttribute", "cppTypeName", null);
        var defaultValue = AttributeUtils.GetAttribute<string?>(memberInfo.Symbol, "CppNativeFieldTypeAttribute", "defaultValue", "{}")
            ?? GetFieldAttribute<string?>(fieldAttributes, memberInfo.Name, "CppNativeFieldTypeForAttribute", "defaultValue", "{}");
        var getterTypeName = AttributeUtils.GetAttribute<string?>(memberInfo.Symbol, "CppNativeFieldTypeAttribute", "getterTypeName", null)
            ?? GetFieldAttribute<string?>(fieldAttributes, memberInfo.Name, "CppNativeFieldTypeForAttribute", "getterTypeName", null);
        var setterTypeName = AttributeUtils.GetAttribute<string?>(memberInfo.Symbol, "CppNativeFieldTypeAttribute", "setterTypeName", null)
            ?? GetFieldAttribute<string?>(fieldAttributes, memberInfo.Name, "CppNativeFieldTypeForAttribute", "setterTypeName", null);
        var useMove = AttributeUtils.GetAttribute<bool>(memberInfo.Symbol, "CppNativeFieldTypeAttribute", "useMove", false)
            || GetFieldAttribute<bool>(fieldAttributes, memberInfo.Name, "CppNativeFieldTypeForAttribute", "useMove", false);
        var readOnly = AttributeUtils.GetAttribute<bool>(memberInfo.Symbol, "CppNativeFieldTypeAttribute", "readOnly", false)
            || GetFieldAttribute<bool>(fieldAttributes, memberInfo.Name, "CppNativeFieldTypeForAttribute", "readOnly", false);
        var includes = AttributeUtils.GetArrayAttribute<string>(memberInfo.Symbol, "CppNativeFieldTypeAttribute", "includes");
        if (includes == null || includes.Count == 0)
            includes = GetFieldAttribute<IReadOnlyList<string>>(fieldAttributes, memberInfo.Name, "CppNativeFieldTypeForAttribute", "includes", []);
        
        return new DeriveMemberCppSettings(
            cppTypeName: cppTypeName,
            defaultValue: defaultValue,
            getterTypeName: getterTypeName,
            setterTypeName: setterTypeName,
            useMove: useMove,
            readOnly: readOnly,
            includes: includes);
    }

    private static bool HasFieldAttribute(
        IReadOnlyList<AttributeData>? fieldAttributes,
        string fieldName,
        string attrName)
    {
        if (fieldAttributes == null)
            return false;

        foreach (var attr in fieldAttributes)
        {
            if (!AttributeUtils.IsAttribute(attr, attrName))
                continue;

            var forField = AttributeUtils.GetAttributeValue<string?>(
                attr,
                "forField",
                null);

            if (string.Equals(forField, fieldName, StringComparison.Ordinal))
                return true;
        }

        return false;
    }

    private static T GetFieldAttribute<T>(IReadOnlyList<AttributeData>? fieldAttributes,
        string fieldName,
        string attrName,
        string keyName,
        T defaultValue)
    {
        if (fieldAttributes == null)
            return defaultValue;
        foreach (var attr in fieldAttributes)
        {
            if (!AttributeUtils.IsAttribute(attr, attrName))
                continue;
            
            var forField = AttributeUtils.GetAttributeValue<string?>(
                attr,
                "forField",
                null);
            if (string.Equals(forField, fieldName, StringComparison.Ordinal))
            {
                return AttributeUtils.GetAttributeValue<T>(
                    attr,
                    keyName,
                    defaultValue);
            }
        }
        
        return defaultValue;
    }

    private static string GetGeneratedPropertyName(string memberName)
    {
        if (string.IsNullOrEmpty(memberName))
            throw new ArgumentException("Member name must not be null or empty.", nameof(memberName));

        // A field whose name is a keyword is written with one, which only the field needs
        memberName = memberName.TrimStart('@');

        if (memberName.StartsWith("_", StringComparison.Ordinal))
        {
            if (memberName.Length == 1)
                return "EmptyNameField";

            return char.ToUpperInvariant(memberName[1]) + memberName.Substring(2);
        }

        if (char.IsUpper(memberName[0]))
            return memberName + "DirtyAware";

        return char.ToUpperInvariant(memberName[0]) + memberName.Substring(1);
    }
}
