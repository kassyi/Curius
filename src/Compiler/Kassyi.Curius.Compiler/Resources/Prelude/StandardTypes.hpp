// Shared by the CUDA prelude (Prelude.cu) and the native CPU prelude (Types.hpp), so that the two define these types
// once and cannot differ. The CPU prelude defines __device__ and __host__ as empty (Platform.hpp).
template <typename T>
struct System_Nullable {
    bool HasValue;
    T Value;
    __device__ inline System_Nullable() : HasValue(false), Value() {}
    __device__ inline System_Nullable(decltype(nullptr)) : HasValue(false), Value() {}
    __device__ inline System_Nullable(T val) : HasValue(true), Value(val) {}
    template <typename U>
    __device__ inline System_Nullable(const System_Nullable<U>& other)
        : HasValue(other.HasValue), Value(static_cast<T>(other.Value)) {}
};

// The scope of a C# using: disposes the resource when control leaves the enclosing block (end, return, break, continue,
// goto). Guards of one block are destroyed in reverse order, as C# disposes nested usings.
template <typename T>
struct __curius_using_scope {
    T& resource;
    __device__ inline ~__curius_using_scope() { resource.__curius_dispose(); }
    // Called by a failed check inside the scope (__curius_trap_unwind), where the thread ends without the destructor
    __device__ inline void __curius_unwind() { resource.__curius_dispose(); }
};

template <class T> __device__ __host__ inline const T* __curius_temp_address(const T& v) { return &v; }
// Only prvalues reach this helper (planned by ReceiverPlanner); the temporary lives until the end of the full
// expression, unlike __curius_temp_address which binds a const reference that must not be written.
template <class T> __device__ __host__ inline T* __curius_temp_mutable_address(T&& v) { return &v; }

// The C++ form of a C# SharedMemory<T>, in a struct field and in the frame of a state machine: the pointer to the
// block's buffer, with the operators that read it as one
template <typename T>
struct Kassyi_Curius_Core_SharedMemory {
    T* data;
    // The length of the Span<T> that the C# SharedMemory<T> holds, which nothing reads here: it gives the wrapper the
    // size of the C# struct, so that a struct with a SharedMemory<T> field has the layout of its C# struct
    int length;
    // A const wrapper is a readonly handle (a field read through an in or readonly receiver): the handle cannot be
    // assigned, while the memory it points to stays writable, as the elements of a readonly C# SharedMemory<T> are
    __device__ inline T& operator[](int index) const { return data[index]; }
    // The frame of a state machine keeps a SharedMemory<T> local, which a device function result or a copy assigns
    __device__ inline Kassyi_Curius_Core_SharedMemory<T>& operator=(T* pointer) { data = pointer; return *this; }
    __device__ inline operator T*() const { return data; }
};

// T as a single name, so that __curius_type<unsigned char>() and __curius_type<int*>() are valid functional casts
template <class T> using __curius_type = T;
