// --- A C# string in device code (both dialects) ---
// Added to a module only when its device source names __curius_string (NativeModuleAssembler.OnDemandHeaders).
// A C# string is immutable, so a read-only view of constant UTF-16 code units keeps its value: data is nullptr for null,
// and a string that exists (also an empty one) has a data pointer. Literals are char16_t arrays, so a code unit is read
// as C# reads it (element 1 of "h" followed by U+00E9 is 0xE9, not a UTF-8 byte). Checks are as __curius_array_at: the site names the place,
// and the release CUDA build keeps the checks of the string functions as it keeps those of arrays.
struct __curius_string {
    const char16_t* data;
    int length;
};

// "<text>" of a constant string: N counts the terminating zero, which C# does not have
template <int N>
__forceinline__ __device__ __curius_string __curius_string_of(const char16_t (&text)[N]) {
    return __curius_string{text, N - 1};
}

// s.Length: a null string fails as C# throws NullReferenceException
template <typename S>
__forceinline__ __device__ int __curius_string_length(__curius_string s, S site) {
    if (s.data == nullptr) {
        __curius_trap_abort(CuriusErrorCode::NullReference, site);
    }
    return s.length;
}

// s[index]: a null string is NullReferenceException (reported at nullSite), an index outside the string
// IndexOutOfRangeException (reported at indexSite)
template <typename S, typename T>
__forceinline__ __device__ char16_t __curius_string_at(__curius_string s, int index, S nullSite, T indexSite) {
    if (s.data == nullptr) {
        __curius_trap_abort(CuriusErrorCode::NullReference, nullSite);
    }
    if (static_cast<unsigned int>(index) >= static_cast<unsigned int>(s.length)) {
        __curius_trap_abort(CuriusErrorCode::IndexOutOfRange, indexSite);
    }
    return s.data[index];
}

// a == b of two strings: ordinal, null equals only null
__forceinline__ __device__ bool __curius_string_equals(__curius_string a, __curius_string b) {
    if (a.data == nullptr || b.data == nullptr) {
        return a.data == b.data;
    }
    if (a.length != b.length) {
        return false;
    }
    for (int i = 0; i < a.length; i++) {
        if (a.data[i] != b.data[i]) {
            return false;
        }
    }
    return true;
}

// string.IsNullOrEmpty(s)
__forceinline__ __device__ bool __curius_string_is_null_or_empty(__curius_string s) {
    return s.data == nullptr || s.length == 0;
}
