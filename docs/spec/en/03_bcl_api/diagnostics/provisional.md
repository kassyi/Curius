---
title: "Provisional Diagnostics (CTMPxxxx)"
site: "Curius Documentation"
published: "2026-12-23T00:00:00.000Z"
language: "en"
description: "C# forms that Curius stops with an error until it supports them."
---

# Provisional Diagnostics (CTMPxxxx)

A provisional diagnostic stops a C# form that Curius will support but does not translate correctly yet. Without it, the form would compile and give a wrong result.

The four digits are the number of the GitHub issue that tracks the form. `CTMP0969` belongs to issue 969. The message says what goes wrong today and when the diagnostic is removed.

A provisional diagnostic is an error. `#pragma warning disable`, `NoWarn` and `.editorconfig` do not turn it off, because the wrong result would come back. `[SuppressMessage]` still hides it, as it hides any other error of an analyzer or a generator. Do not use it here.

With `RunAnalyzers=false` the C# compiler does not report the diagnostic. The generated C++ or CUDA code still holds an `#error` with the same ID, which stops the native compiler. A build that also skips the native compiler shows no error.

## Provisional Codes

No form is stopped this way at the moment.
