// --- Standard Types & Structures ---
struct float2 { float x, y; };
struct float3 { float x, y, z; };
struct float4 { float x, y, z, w; };
struct uint3 { uint32_t x, y, z; };
struct dim3 { uint32_t x, y, z; };

#include "Prelude/StandardTypes.hpp"
enum class CuriusErrorCode : int32_t {
    None = 0,
    NotSupported = 1,
    InvalidOperation = 2,
    IndexOutOfRange = 3,
    ArgumentOutOfRange = 4,
    Argument = 5,
    NullReference = 6,
    DivideByZero = 7,
    Overflow = 8,
    DataRace = 9,
    SwitchExpression = 10,
    ArgumentNull = 11,
    Throw = 12,
    InsufficientExecutionStack = 13
};
// A failed C# check: records the error and ends the thread's kernel step (ErrorChannel.hpp). [[noreturn]] belongs on
// the first declaration, so that every check below already knows that the call does not return. inline and the cold
// attributes are on the definition only: GCC warns when a declaration that is not a definition combines inline and
// noinline
[[noreturn]] void __curius_trap(CuriusErrorCode code, const char* message);
// The same with the place of the check in the kernel's error site table (ErrorChannel.hpp). Declared here as well:
// the calls of CuriusArray below have a non-dependent argument type, which g++ binds where it reads them
[[noreturn]] void __curius_trap(CuriusErrorCode code, uint32_t site_id);

template <CuriusErrorCode ErrorCode>
inline const char* __curius_range_message() {
    if (ErrorCode == CuriusErrorCode::IndexOutOfRange) {
        return "Index was outside the bounds of the array.";
    }
    if (ErrorCode == CuriusErrorCode::Argument) {
        return "Offset and length were out of bounds for the array or count is greater than the number of elements from index to the end of the source collection.";
    }
    return "Index was out of range.";
}

// The message of a view without an array (CheckedSlice, CheckedCopyTo), as .NET words it
template <CuriusErrorCode ErrorCode>
inline const char* __curius_view_message() {
    if (ErrorCode == CuriusErrorCode::InvalidOperation) {
        return "The underlying array is null.";
    }
    if (ErrorCode == CuriusErrorCode::ArgumentNull) {
        return "Value cannot be null. (Parameter 'destinationArray')";
    }
    return "Object reference not set to an instance of an object.";
}

// text[index] of a constant C# string, written as a UTF-16 literal (u"..."): the code unit C# reads, and
// IndexOutOfRangeException outside the string. N counts the terminating zero, which C# does not have
template <int N>
inline char16_t __curius_string_char(const char16_t (&text)[N], int index) {
    if (static_cast<unsigned int>(index) >= static_cast<unsigned int>(N - 1)) {
        __curius_trap(CuriusErrorCode::IndexOutOfRange, "Index was outside the bounds of the array.");
        return 0;
    }
    return text[index];
}

// A C# array or span: data is nullptr for a null array (and the default span), and never nullptr for an array that
// exists, also an empty one (#706). flags is the reserved padding after length (16 bytes), always 0
template <typename T>
struct CuriusArray {
    T* data;
    int length;
    int flags;

    inline CuriusArray() : data(nullptr), length(0), flags(0) {}
    inline CuriusArray(T* d, int l) : data(d), length(l), flags(0) {}
    // A stack array (T name[N]) viewed as a span or array argument; T may be const for a ReadOnlySpan. Curius reports the
    // uses that would keep the view beyond the array's scope (CURI0091)
    template <int N>
    inline CuriusArray(T (&storage)[N]) : data(storage), length(N), flags(0) {}

    // The span members that C# calls on a span or an array (Span<T>.Slice, Span<T>.Fill, MemoryExtensions.AsSpan)
    template <CuriusErrorCode ErrorCode = CuriusErrorCode::ArgumentOutOfRange>
    inline CuriusArray<T> Slice(int start, const char* message = nullptr) const {
        if (static_cast<unsigned int>(start) > static_cast<unsigned int>(length)) {
            __curius_trap(ErrorCode, message != nullptr ? message : __curius_range_message<ErrorCode>());
        }
        return CuriusArray<T>(data + start, length - start);
    }
    template <CuriusErrorCode ErrorCode = CuriusErrorCode::ArgumentOutOfRange>
    inline CuriusArray<T> Slice(int start, int count, const char* message = nullptr, const char* countMessage = nullptr) const {
        if (static_cast<unsigned int>(start) > static_cast<unsigned int>(length)) {
            __curius_trap(ErrorCode, message != nullptr ? message : __curius_range_message<ErrorCode>());
        }
        if (static_cast<unsigned int>(count) > static_cast<unsigned int>(length - start)) {
            __curius_trap(ErrorCode, countMessage != nullptr ? countMessage : message != nullptr ? message : __curius_range_message<ErrorCode>());
        }
        return CuriusArray<T>(data + start, count);
    }
    // The same with error sites (ErrorSiteTable) that carry the message and the parameter name C# gives each failure: a
    // start outside the array reports startSite, a count past its end countSite (startSite when countSite is 0)
    template <CuriusErrorCode ErrorCode = CuriusErrorCode::ArgumentOutOfRange>
    inline CuriusArray<T> Slice(int start, int count, uint32_t startSite, uint32_t countSite = 0u) const {
        if (static_cast<unsigned int>(start) > static_cast<unsigned int>(length)) {
            __curius_trap(ErrorCode, startSite);
            return CuriusArray<T>();
        }
        if (static_cast<unsigned int>(count) > static_cast<unsigned int>(length - start)) {
            __curius_trap(ErrorCode, countSite != 0u ? countSite : startSite);
            return CuriusArray<T>();
        }
        return CuriusArray<T>(data + start, count);
    }
    // One side of Array.Copy, in the order of CopyImpl of .NET 10 (the source side first: length, source index, source
    // range; then the destination side: destination index, destination range; .NET 8 and 9 check both indexes before
    // both ranges). A negative length is ArgumentOutOfRange (length), a negative index ArgumentOutOfRange (sourceIndex
    // or destinationIndex), a range past the end Argument (sourceArray or destinationArray). Each failure is an error
    // site (uint32_t) or a message (const char*)
    template <typename S>
    inline CuriusArray<T> CopySlice(int start, int count, S lengthSite, S indexSite, S longSite) const {
        if (count < 0) {
            __curius_trap(CuriusErrorCode::ArgumentOutOfRange, lengthSite);
            return CuriusArray<T>();
        }
        if (start < 0) {
            __curius_trap(CuriusErrorCode::ArgumentOutOfRange, indexSite);
            return CuriusArray<T>();
        }
        if (start > length || count > length - start) {
            __curius_trap(CuriusErrorCode::Argument, longSite);
            return CuriusArray<T>();
        }
        return CuriusArray<T>(data + start, count);
    }
    inline void Fill(const T& value) const { for (int i = 0; i < length; i++) { data[i] = value; } }
    inline void Clear() const { for (int i = 0; i < length; i++) { data[i] = T{}; } }
    // Ported from dotnet/runtime src/libraries/System.Private.CoreLib/src/System/MemoryExtensions.cs
    // (MIT License, commit e750854de9ad6a2ced72feb9b8008e506f04608f): in-place two-pointer swap for Span<T>.Reverse.
    inline void Reverse() const {
        for (int i = 0, j = length - 1; i < j; i++, j--) {
            T tmp = data[i];
            data[i] = data[j];
            data[j] = tmp;
        }
    }
    // Ported from dotnet/runtime src/libraries/System.Private.CoreLib/src/System/Span.Fast.cs and Buffer.cs
    // (MIT License, commit e750854de9ad6a2ced72feb9b8008e506f04608f):
    // CopyTo / TryCopyTo check (uint)length <= (uint)destination.length and copy with memmove overlap semantics.
    template <typename U>
    inline bool TryCopyTo(CuriusArray<U> destination) const {
        if (static_cast<unsigned int>(length) > static_cast<unsigned int>(destination.length)) {
            return false;
        }
        const U* src = data;
        U* dst = destination.data;
        if (dst == src || length <= 0) {
            return true;
        }
        unsigned long long srcAddr = reinterpret_cast<unsigned long long>(src);
        unsigned long long dstAddr = reinterpret_cast<unsigned long long>(dst);
        unsigned long long byteCount = static_cast<unsigned long long>(length) * sizeof(U);
        if (dstAddr - srcAddr < byteCount) {
            for (int i = length - 1; i >= 0; i--) {
                dst[i] = src[i];
            }
        } else {
            for (int i = 0; i < length; i++) {
                dst[i] = src[i];
            }
        }
        return true;
    }
    template <typename U>
    inline void CopyTo(CuriusArray<U> destination) const {
        if (!TryCopyTo(destination)) {
            __curius_trap(CuriusErrorCode::Argument, "Destination is too short. (Parameter 'destination')");
        }
    }
    // Slice and CopyTo of an ArraySegment<T> or ImmutableArray<T> (ArrayViewMethods.GetChecks): a default value has no
    // array (data is nullptr; an empty one has an array), which C# reports first (IfDefault); CopyTo then reports a
    // destination without an array (IfDestinationNull, None for a span) before it compares the lengths
    template <CuriusErrorCode IfDefault>
    inline CuriusArray<T> CheckedSlice(int start) const {
        if (data == nullptr) {
            __curius_trap(IfDefault, __curius_view_message<IfDefault>());
            return CuriusArray<T>();
        }
        return Slice(start);
    }
    template <CuriusErrorCode IfDefault>
    inline CuriusArray<T> CheckedSlice(int start, int count) const {
        if (data == nullptr) {
            __curius_trap(IfDefault, __curius_view_message<IfDefault>());
            return CuriusArray<T>();
        }
        return Slice(start, count);
    }
    template <CuriusErrorCode IfDefault, CuriusErrorCode IfDestinationNull, typename U>
    inline void CheckedCopyTo(CuriusArray<U> destination) const {
        if (IfDefault != CuriusErrorCode::None && data == nullptr) {
            __curius_trap(IfDefault, __curius_view_message<IfDefault>());
            return;
        }
        if (IfDestinationNull != CuriusErrorCode::None && destination.data == nullptr) {
            __curius_trap(IfDestinationNull, __curius_view_message<IfDestinationNull>());
            return;
        }
        if (IfDestinationNull == CuriusErrorCode::ArgumentNull) {
            // The destination is an array, which C# copies into through Array.Copy and names destinationArray
            if (!TryCopyTo(destination)) {
                __curius_trap(CuriusErrorCode::Argument, "Destination array was not long enough. Check the destination index, length, and the array's lower bounds. (Parameter 'destinationArray')");
            }
            return;
        }
        CopyTo(destination);
    }
    // The range of Array.Reverse(array, index, count): .NET throws ArgumentOutOfRangeException for a negative start or
    // count and ArgumentException when the range passes the end
    inline CuriusArray<T> AsSpanOfArray(
        int start,
        int count,
        const char* outOfRangeMessage,
        const char* argumentMessage) const {
        if (start < 0 || count < 0) {
            __curius_trap(CuriusErrorCode::ArgumentOutOfRange, outOfRangeMessage);
        }
        return Slice<CuriusErrorCode::Argument>(start, count, argumentMessage);
    }
    inline CuriusArray<T> AsSpan() const { return *this; }
    template <CuriusErrorCode ErrorCode = CuriusErrorCode::ArgumentOutOfRange>
    inline CuriusArray<T> AsSpan(int start, const char* message = nullptr) const { return Slice<ErrorCode>(start, message); }
    template <CuriusErrorCode ErrorCode = CuriusErrorCode::ArgumentOutOfRange>
    inline CuriusArray<T> AsSpan(int start, int count, const char* message = nullptr, const char* countMessage = nullptr) const { return Slice<ErrorCode>(start, count, message, countMessage); }
    template <CuriusErrorCode ErrorCode = CuriusErrorCode::ArgumentOutOfRange>
    inline CuriusArray<T> AsSpan(int start, int count, uint32_t startSite, uint32_t countSite = 0u) const { return Slice<ErrorCode>(start, count, startSite, countSite); }
    inline bool IsEmpty() const { return length <= 0; }
    
    // Implicit conversion from CuriusArray<U> to CuriusArray<T> where U and T differ only in const: T to const T, and
    // const T back to T. C# converts a [GpuReadOnly] array (const elements here) to every array and span type of its
    // element, so the const is removed here and the code that only reads builds. [GpuReadOnly] promises that no
    // thread writes the array during the launch, through any alias; Curius reports the writes it sees (CURI0118)
    template <typename U>
    inline CuriusArray(const CuriusArray<U>& other)
        : data(const_cast<T*>(other.data)), length(other.length), flags(other.flags) {}
    inline T* begin() { return data; }
    inline T* end() { return data + length; }
    inline T* begin() const { return data; }
    inline T* end() const { return data + length; }
    inline int size() const { return length; }
    inline T& operator[](int index) { return data[index]; }
    inline T& operator[](int index) const { return data[index]; }
    // An element at a C# index of type uint, long or ulong. The index is compared with the length at its own width:
    // narrowing it to int first would wrap 2^32 to element 0. An exact match also wins over the built-in pointer subscript
    // reached through operator T*(), which made a long long index ambiguous (MSVC C2666, nvcc)
    inline T& operator[](unsigned int index) { return data[ElementIndex(static_cast<unsigned long long>(index))]; }
    inline T& operator[](unsigned int index) const { return data[ElementIndex(static_cast<unsigned long long>(index))]; }
    inline T& operator[](long index) { return data[ElementIndex(static_cast<long long>(index))]; }
    inline T& operator[](long index) const { return data[ElementIndex(static_cast<long long>(index))]; }
    inline T& operator[](unsigned long index) { return data[ElementIndex(static_cast<unsigned long long>(index))]; }
    inline T& operator[](unsigned long index) const { return data[ElementIndex(static_cast<unsigned long long>(index))]; }
    inline T& operator[](long long index) { return data[ElementIndex(index)]; }
    inline T& operator[](long long index) const { return data[ElementIndex(index)]; }
    inline T& operator[](unsigned long long index) { return data[ElementIndex(index)]; }
    inline T& operator[](unsigned long long index) const { return data[ElementIndex(index)]; }
    // IndexOutOfRangeException outside the array, as C# throws it at ldelem / stelem; a negative index is a large unsigned one
    inline int ElementIndex(long long index) const {
        if (static_cast<unsigned long long>(index) >= static_cast<unsigned long long>(static_cast<unsigned int>(length))) {
            __curius_trap(CuriusErrorCode::IndexOutOfRange, "Index was outside the bounds of the array.");
        }
        return static_cast<int>(index);
    }
    inline int ElementIndex(unsigned long long index) const {
        if (index >= static_cast<unsigned long long>(static_cast<unsigned int>(length))) {
            __curius_trap(CuriusErrorCode::IndexOutOfRange, "Index was outside the bounds of the array.");
        }
        return static_cast<int>(index);
    }
    inline operator T*() { return data; }
    inline operator T*() const { return data; }
};

// The checked conversion of a ulong array index to long before the array is checked for null or bounds (#1988): C#
// converts the index with conv.ovf.i.un when it is evaluated, so an index above long.MaxValue throws OverflowException
// before a null check or the right side of an assignment
inline long long __curius_array_index_u64(unsigned long long index) {
    if (index > 0x7FFFFFFFFFFFFFFFull) {
        __curius_trap(CuriusErrorCode::Overflow, "Arithmetic operation resulted in an overflow.");
    }
    return static_cast<long long>(index);
}

// A stack array (T name[N]) viewed as a span, for a receiver or a template argument that deduces CuriusArray<T>
template <typename T, int N>
inline CuriusArray<T> __curius_stackalloc_span(T (&storage)[N]) { return CuriusArray<T>(storage, N); }
// The array operand of a System.Array method (Array.Fill, Clear, Reverse): ArgumentNullException for a null array,
// before any other check of the call, as .NET throws it
template <typename T>
inline CuriusArray<T> __curius_array_argument(CuriusArray<T> array) {
    if (array.data == nullptr) {
        __curius_trap(CuriusErrorCode::ArgumentNull, "Value cannot be null. (Parameter 'array')");
        return CuriusArray<T>();
    }
    return array;
}
// The source operand of Array.Copy, checked with its destination first: ArgumentNullException for a null source, then
// for a null destination, before the lengths, as .NET checks them
template <typename T, typename U>
inline CuriusArray<T> __curius_copy_arguments(CuriusArray<T> source, CuriusArray<U> destination) {
    if (source.data == nullptr) {
        __curius_trap(CuriusErrorCode::ArgumentNull, "Value cannot be null. (Parameter 'sourceArray')");
        return CuriusArray<T>();
    }
    if (destination.data == nullptr) {
        __curius_trap(CuriusErrorCode::ArgumentNull, "Value cannot be null. (Parameter 'destinationArray')");
        return CuriusArray<T>();
    }
    return source;
}
// The storage of a stackalloc outside a declaration, declared before the statement: zeroed where the stackalloc is
// evaluated (every evaluation, as C# allocates a new block each time), then viewed as a span
template <typename T, int N>
inline CuriusArray<T> __curius_stackalloc_zero(T (&storage)[N]) {
    for (int i = 0; i < N; i++) { storage[i] = T{}; }
    return CuriusArray<T>(storage, N);
}

template <typename T>
struct Kassyi_Curius_Core_SharedMemory {
    T* data;
    inline T& operator[](int index) { return data[index]; }
    inline const T& operator[](int index) const { return data[index]; }
    // The frame of a state machine keeps a SharedMemory<T> local, which a device function result or a copy assigns
    inline Kassyi_Curius_Core_SharedMemory<T>& operator=(T* pointer) { data = pointer; return *this; }
    inline operator T*() { return data; }
    inline operator const T*() const { return data; }
};
