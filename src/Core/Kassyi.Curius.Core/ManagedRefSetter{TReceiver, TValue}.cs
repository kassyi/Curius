using System.ComponentModel;

namespace Kassyi.Curius.Core;

/// <summary>The setter of a property of a value type, which takes the variable it belongs to by reference.</summary>
/// <typeparam name="TReceiver">The type of the variable.</typeparam>
/// <typeparam name="TValue">The type of the property.</typeparam>
/// <param name="receiver">The variable.</param>
/// <param name="value">The value to set.</param>
[EditorBrowsable(EditorBrowsableState.Never)]
public delegate void ManagedRefSetter<TReceiver, TValue>(ref TReceiver receiver, TValue value);
