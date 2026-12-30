using System.ComponentModel;

namespace Kassyi.Curius.Core;

/// <summary>The getter of a property of a value type, which takes the variable it belongs to by reference.</summary>
/// <typeparam name="TReceiver">The type of the variable.</typeparam>
/// <typeparam name="TValue">The type of the property.</typeparam>
/// <param name="receiver">The variable.</param>
/// <returns>The value of the property.</returns>
[EditorBrowsable(EditorBrowsableState.Never)]
public delegate TValue ManagedRefGetter<TReceiver, TValue>(ref TReceiver receiver);
