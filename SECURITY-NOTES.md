# Security notes

## CodeQL: `java/android/unsafe-content-uri-resolution` in `MainActivity.readUri`

Status: **dismissed as a false positive** (2026-12-19). This note records why, so the
reasoning stays next to the code instead of only in the GitHub alert.

### What the code does

Every content URI that reaches `ContentResolver.openInputStream` — from `intent.data`,
from `Intent.EXTRA_STREAM`, from the file picker, and from the saved "last file" entry —
goes through `readUri`, which refuses the URI unless all of these hold:

1. the scheme is `content` (a `file://` URI cannot be used to point at an arbitrary path);
2. the URI has a non-blank authority;
3. the URI's path, resolved to its canonical path, is not `/data` and is not under
   `/data/`, so it cannot reach another app's private files or this app's own;
4. the app actually holds a read grant for that URI — either a persisted grant taken
   from the picker, or a live grant (`checkUriPermission(...) == PERMISSION_GRANTED`)
   from the app that shared the file.

If any check fails, `readUri` throws `SecurityException` and the file is not opened.

### Why the query's suggested remedies are not used

- **An allow list of content providers** would reject files from any provider not on the
  list. This app is meant to open accounting files sent over WhatsApp, Gmail, Drive or any
  other app the user has, so a fixed allow list would break the main use case.
- **`java.nio.file.Path.normalize()`** (the query's "good" example) is API 26+.
  This app supports `minSdk 24`, so that call is not available on Android 7 devices.
  The canonical-path check above gives the same protection with `java.io.File`.

### Why the remaining flow is not exploitable

A URI supplied by a hostile app carries no read grant for this app, so check 4 fails and
nothing is read. A URI that does carry a grant points at a file the user or the sharing
app deliberately handed over, which is exactly what the app is for. The path check in
check 3 additionally blocks the `/data` traversal case the query describes, even when a
grant exists.

Every future change to `readUri` must keep all four checks.
