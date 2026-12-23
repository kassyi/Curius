namespace Kassyi.Curius.Compiler.Analysis;

/// <summary>What a <see cref="UniformityEvent"/> does.</summary>
internal enum UniformityEventKind
{
    /// <summary>A parameter receives its variance.</summary>
    Define,

    /// <summary>
    /// A parameter of a local function receives the variance of its argument, or the result of a local function call
    /// the variance of the value its body returns.
    /// </summary>
    Bind,

    /// <summary>
    /// The result of a lambda, or of a local function converted to a delegate, receives the variance of a value it
    /// returns, with its own parameters taken as uniform: what the lambda adds to a call it is passed to (the values it
    /// captures and the thread indices it reads).
    /// </summary>
    BindLambdaResult,

    /// <summary>An operation writes locals, parameters or a flow capture.</summary>
    Write,

    /// <summary>An operation is evaluated; only read while recording the variance of each expression.</summary>
    Observe,

    /// <summary>
    /// A call that may run a lambda or local function through a delegate: the body writes and returns what the values at
    /// the call make it (<see cref="UniformityDelegateCalls"/>).
    /// </summary>
    DelegateCall,

    /// <summary>A call that reaches a barrier; only read while recording the variance of its arguments.</summary>
    Site,

    /// <summary>An element of memory the threads share is written (<see cref="MemoryUniformity"/>).</summary>
    MemoryWrite,

    /// <summary>A barrier: the memory written before it is no more variant than the variance of the event.</summary>
    MemorySync,

    /// <summary>A call: the barrier its callee passes on every path, then the memory it writes.</summary>
    MemoryCall
}
