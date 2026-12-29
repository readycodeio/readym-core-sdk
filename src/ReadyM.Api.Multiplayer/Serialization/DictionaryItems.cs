using System;
using System.Collections.Generic;
using System.ComponentModel;

namespace ReadyM.Api.Multiplayer.Serialization;

/// <exclude />
/// <summary>
/// Walks a dictionary in generated code. A <see cref="Dictionary{TKey, TValue}"/> is walked without an allocation, which a
/// foreach over its interface makes.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public struct DictionaryItems<TKey, TValue> : IDisposable
    where TKey : notnull
{
    private readonly IEnumerator<KeyValuePair<TKey, TValue>>? _any;
    private readonly bool _isDictionary;
    private Dictionary<TKey, TValue>.Enumerator _dictionary;

    /// <param name="items">The dictionary, or null for an empty one.</param>
    public DictionaryItems(IReadOnlyDictionary<TKey, TValue>? items)
    {
        if (items is Dictionary<TKey, TValue> dictionary)
        {
            _isDictionary = true;
            _dictionary = dictionary.GetEnumerator();
        }
        else
        {
            _any = items?.GetEnumerator();
        }
    }

    public readonly DictionaryItems<TKey, TValue> GetEnumerator() => this;

    public readonly KeyValuePair<TKey, TValue> Current => _isDictionary ? _dictionary.Current : _any!.Current;

    public bool MoveNext() => _isDictionary ? _dictionary.MoveNext() : _any is not null && _any.MoveNext();

    public readonly void Dispose() => _any?.Dispose();
}
