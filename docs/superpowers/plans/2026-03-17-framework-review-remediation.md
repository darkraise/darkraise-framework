# Darkraise Framework Review Remediation Plan

> **For agentic workers:** REQUIRED: Use superpowers:subagent-driven-development (if subagents available) or superpowers:executing-plans to implement this plan. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Fix all critical bugs, important correctness issues, design simplifications, and housekeeping items identified in the comprehensive framework review — organized into 6 phases ordered by risk and dependency.

**Architecture:** Each phase targets one severity tier and can be committed independently. Phases 1–2 are correctness-critical. Phases 3–4 are structural improvements. Phases 5–6 are polish and coverage. Each task within a phase is independent unless noted.

**Tech Stack:** .NET 10, C# latest, xUnit, WPF

---

## Phase 1: Critical Bugs (safety/correctness — fix first)

These are silent correctness failures, deadlocks, or logic errors that affect runtime behavior.

---

### Task 1.1: Fix JobExecutor timeout token bypass

**Files:**
- Modify: `src/Darkraise/Jobs/Server/JobExecutor.cs` (lines 78–88)
- Test: `tests/Darkraise.Tests/Jobs/JobExecutorTests.cs` (add timeout test)

**Context:** `typedMethod.Invoke(...)` starts the job eagerly on line 81. The `ct` parameter in `ExecuteWithTimeout(ct => (Task)invokeResult, ...)` is never passed to the job. Typed jobs with args ignore their configured timeout.

- [ ] **Step 1: Write a failing test for typed-job timeout**

```csharp
[Fact]
public async Task ExecuteAsync_TypedJobWithArgs_RespectsTimeout()
{
    // Arrange: a job that blocks for 10 seconds, with a 100ms timeout configured
    var job = CreateJobRecord<SlowTypedJob>(timeout: TimeSpan.FromMilliseconds(100));
    var executor = CreateExecutor();

    // Act & Assert: should complete within ~200ms (timeout + margin), not 10s
    var sw = Stopwatch.StartNew();
    await executor.ExecuteAsync(job, CancellationToken.None);
    sw.Stop();

    Assert.True(sw.ElapsedMilliseconds < 2000, $"Job ran for {sw.ElapsedMilliseconds}ms — timeout was not enforced");
    // Job should be marked as failed (timeout)
    Assert.Equal(JobStatus.Failed, job.Status);
}
```

- [ ] **Step 2: Run test to verify it fails**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "ExecuteAsync_TypedJobWithArgs_RespectsTimeout" -v n`
Expected: FAIL — job runs for the full duration, timeout is not enforced.

- [ ] **Step 3: Fix the invocation to defer inside the lambda**

In `JobExecutor.cs`, replace the eager invocation pattern:

```csharp
// BEFORE (broken):
var invokeResult = typedMethod.Invoke(jobInstance, [args, context, cancellationToken])
    ?? throw new InvalidOperationException("...");
await ExecuteWithTimeout(ct => (Task)invokeResult, job, cancellationToken);

// AFTER (fixed):
await ExecuteWithTimeout(
    ct =>
    {
        var result = typedMethod.Invoke(jobInstance, [args, context, ct])
            ?? throw new InvalidOperationException($"Job {job.JobType} returned null from typed Handle method.");
        return (Task)result;
    },
    job,
    cancellationToken);
```

- [ ] **Step 4: Run test to verify it passes**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "ExecuteAsync_TypedJobWithArgs_RespectsTimeout" -v n`
Expected: PASS

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Jobs/Server/JobExecutor.cs tests/Darkraise.Tests/Jobs/JobExecutorTests.cs
git commit -m "fix(jobs): pass cancellation token into typed job invocation lambda

The timeout CancellationToken was never forwarded to the job because
typedMethod.Invoke() was called eagerly outside the lambda. Defer
invocation inside ExecuteWithTimeout so the timeout CTS is linked."
```

---

### Task 1.2: Fix CronExpression AND vs OR semantics

**Files:**
- Modify: `src/Darkraise/Jobs/Cron/CronExpression.cs` (lines 92–96, 119)
- Test: `tests/Darkraise.Tests/Jobs/CronExpressionTests.cs` (add OR-semantics tests)

**Context:** POSIX cron requires OR when both day-of-month and day-of-week are non-wildcard. Current implementation uses AND. `0 0 15 * 5` should fire on the 15th of every month AND on every Friday, not only Fridays that are the 15th.

- [ ] **Step 1: Write failing tests for OR semantics**

```csharp
[Theory]
[InlineData("0 0 15 * 5", 2026, 3, 20, true)]  // Friday March 20 (not 15th) — should match
[InlineData("0 0 15 * 5", 2026, 3, 15, true)]   // March 15 (not Friday) — should match
[InlineData("0 0 15 * 5", 2026, 3, 16, false)]   // March 16 (not 15th, not Friday) — should NOT match
public void Matches_DayOfMonthAndDayOfWeek_UsesOrSemantics(
    string expression, int year, int month, int day, bool expected)
{
    var cron = CronExpression.Parse(expression);
    var time = new DateTime(year, month, day, 0, 0, 0, DateTimeKind.Utc);
    Assert.Equal(expected, cron.Matches(time));
}
```

- [ ] **Step 2: Run tests to verify they fail**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "Matches_DayOfMonthAndDayOfWeek_UsesOrSemantics" -v n`
Expected: FAIL — the Friday-only case fails because AND requires both conditions.

- [ ] **Step 3: Implement OR semantics when both fields are non-wildcard**

In `CronExpression.cs`, update `Matches()`:

```csharp
public bool Matches(DateTime time)
{
    if (!Minute.Matches(time.Minute)) return false;
    if (!Hour.Matches(time.Hour)) return false;
    if (!Month.Matches(time.Month)) return false;

    // POSIX cron: if both day-of-month and day-of-week are restricted (non-wildcard),
    // use OR semantics — match if EITHER condition is satisfied.
    bool domMatch = DayOfMonth.Matches(time.Day);
    bool dowMatch = DayOfWeek.Matches((int)time.DayOfWeek);

    if (!DayOfMonth.IsWildcard && !DayOfWeek.IsWildcard)
        return domMatch || dowMatch;

    return domMatch && dowMatch;
}
```

Apply the same logic in `GetNextOccurrence()` where day matching is checked.

- [ ] **Step 4: Run all cron tests**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "Cron" -v n`
Expected: All PASS

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Jobs/Cron/CronExpression.cs tests/Darkraise.Tests/Jobs/CronExpressionTests.cs
git commit -m "fix(jobs): use OR semantics for cron day-of-month + day-of-week

POSIX cron specifies OR when both fields are non-wildcard. The previous
AND semantics caused expressions like '0 0 15 * 5' to match only
Fridays that fall on the 15th instead of all 15ths and all Fridays."
```

---

### Task 1.3: Fix PaginationViewModel command recreation

**Files:**
- Modify: `src/Darkraise.WpfEx/ViewModels/PaginationViewModel.cs` (lines 74–97)

**Context:** Each command property is `=> new RelayCommand(...)`, allocating a new instance every time the binding engine reads it. This breaks `CanExecuteChanged` — WPF holds a reference to the first instance but never sees updates from the new ones. The actual constructor takes `int totalPage = 0`, and navigation methods are `FirstPage()`, `PreviousPage()`, `NextPage()`, `LastPage()`, `GoToPage(int)`.

- [ ] **Step 1: Cache all five commands as fields initialized in the constructor**

```csharp
public PaginationViewModel(int totalPage = 0)
{
    if (totalPage > 1)
    {
        TotalPage = totalPage;
    }

    FirstPageCommand = new RelayCommand(FirstPage);
    PreviousPageCommand = new RelayCommand(PreviousPage);
    NextPageCommand = new RelayCommand(NextPage);
    LastPageCommand = new RelayCommand(LastPage);
    GoToPageCommand = new RelayCommand<object>(p =>
    {
        if (p is int page) GoToPage(page);
    });
}

public ICommand FirstPageCommand { get; }
public ICommand PreviousPageCommand { get; }
public ICommand NextPageCommand { get; }
public ICommand LastPageCommand { get; }
public ICommand GoToPageCommand { get; }
```

Remove the five expression-bodied properties (lines 74–97).

- [ ] **Step 2: Build and verify**

Run: `dotnet build src/Darkraise.WpfEx/Darkraise.WpfEx.csproj`
Expected: Build succeeds.

- [ ] **Step 3: Commit**

```bash
git add src/Darkraise.WpfEx/ViewModels/PaginationViewModel.cs
git commit -m "fix(wpf): cache PaginationViewModel commands as fields

Expression-bodied properties allocated new RelayCommand instances on
every read, breaking WPF CanExecuteChanged binding."
```

---

### Task 1.4: Fix `async void OnSaveSuccess` in collection/list ViewModels

**Files:**
- Modify: `src/Darkraise.WpfEx/ViewModels/CollectionViewModelBase.cs` (lines 142–168)
- Modify: `src/Darkraise.WpfEx/ViewModels/ListViewModelBase.cs` (lines 242–268)

**Context:** Both files have `private async void OnSaveSuccess(object? s, TModel e)` which can crash the process on unobserved exceptions. The handler signature is `(object? s, TModel e)`, not `(object? sender, EventArgs e)`. Both files have a cleanup-in-finally pattern where the handler unsubscribes itself (line 165–166 in Collection, line 265–266 in List), plus the `try/finally` at the subscription site also unsubscribes. This double-unsubscription must be preserved.

- [ ] **Step 1: Convert both handlers — preserve the cleanup pattern**

In both files, change the handler to `async Task` and wrap the subscription:

```csharp
// CollectionViewModelBase.cs — subscription site (lines 142–150):
editor.SaveSuccess += OnSaveSuccess;
try
{
    await ShowEditor(editor);
}
finally
{
    editor.SaveSuccess -= OnSaveSuccess;
}

// The handler becomes async Task with a wrapper:
private void OnSaveSuccess(object? s, TModel e)
{
    _ = OnSaveSuccessCore(s, e);
}

private async Task OnSaveSuccessCore(object? s, TModel e)
{
    try
    {
        await RefreshData();
    }
    catch (Exception ex)
    {
        Logger.Error(ex.Message, ex);
    }
    finally
    {
        if (s is EditorViewModelBase<TModel> ed)
            ed.SaveSuccess -= OnSaveSuccess;
    }
}
```

Apply the same pattern in `ListViewModelBase.cs` (where `RefreshData` takes `Pagination?.CurrentPage ?? 1`).

- [ ] **Step 2: Build and verify**

Run: `dotnet build src/Darkraise.WpfEx/Darkraise.WpfEx.csproj`
Expected: Build succeeds, no warnings.

- [ ] **Step 3: Commit**

```bash
git add src/Darkraise.WpfEx/ViewModels/CollectionViewModelBase.cs src/Darkraise.WpfEx/ViewModels/ListViewModelBase.cs
git commit -m "fix(wpf): replace async void OnSaveSuccess with async Task

Async void event handlers caused unobserved exceptions to crash the
process. Now uses async Task with error-logging continuation."
```

---

### Task 1.5: Fix RestRequestBuilder sync-over-async deadlock

**Files:**
- Modify: `src/Darkraise/Net/Http/RestRequestBuilder.cs` (lines 73–74, 92)

**Context:** `.GetAwaiter().GetResult()` on `ReadAsByteArrayAsync()` deadlocks on WPF's single-threaded SynchronizationContext. Store a content factory instead.

- [ ] **Step 1: Replace eager content materialization with factory pattern**

```csharp
// Add a content factory field:
private Func<HttpContent>? _contentFactory;

// BEFORE (WithFormBody):
var content = new FormUrlEncodedContent(formData);
_bodyBytes = content.ReadAsByteArrayAsync().GetAwaiter().GetResult();

// AFTER:
public RestRequestBuilder WithFormBody(IEnumerable<KeyValuePair<string, string>> formData)
{
    var data = formData.ToList(); // capture
    _contentFactory = () => new FormUrlEncodedContent(data);
    _bodyContentType = ContentType.FormUrlEncoded;
    return this;
}
```

Apply the same pattern to `WithMultipartBody`. Update `BuildHttpRequest` to use `_contentFactory()` when building the `HttpRequestMessage`.

- [ ] **Step 2: Build and run existing REST client tests**

Run: `dotnet build src/Darkraise/Darkraise.csproj && dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "Rest" -v n`
Expected: All PASS

- [ ] **Step 3: Commit**

```bash
git add src/Darkraise/Net/Http/RestRequestBuilder.cs
git commit -m "fix(http): remove sync-over-async in WithFormBody/WithMultipartBody

Replaced .GetAwaiter().GetResult() on ReadAsByteArrayAsync() with a
content factory pattern. The previous code deadlocked on WPF's
single-threaded SynchronizationContext."
```

---

### Task 1.6: Fix DefaultTrackingMemoryCache race condition

**Files:**
- Modify: `src/Darkraise/RateLimitation/DefaultTrackingMemoryCache.cs` (lines 25–33)

**Context:** Two concurrent callers both see a cache miss, both invoke the factory (remote API call), one result is silently discarded. Use `Lazy<Task<T>>` for atomic factory execution.

- [ ] **Step 1: Replace check-then-set with atomic GetOrAdd**

```csharp
private readonly ConcurrentDictionary<string, Lazy<Task<object>>> _lazies = new();

public async Task<T> GetOrCreate<T>(string key, Func<Task<T>> valueFactory)
{
    var lazy = _lazies.GetOrAdd(key, _ => new Lazy<Task<object>>(
        async () => (object)(await valueFactory())!,
        LazyThreadSafetyMode.ExecutionAndPublication));

    return (T)await lazy.Value;
}
```

Ensure `Remove`/`Clear` methods also clear the `_lazies` dictionary.

- [ ] **Step 2: Build**

Run: `dotnet build src/Darkraise/Darkraise.csproj`
Expected: Build succeeds.

- [ ] **Step 3: Commit**

```bash
git add src/Darkraise/RateLimitation/DefaultTrackingMemoryCache.cs
git commit -m "fix(rate-limit): use Lazy<Task<T>> for atomic cache factory execution

Two concurrent callers could both invoke the factory (remote API call)
and silently discard one result. Now uses ConcurrentDictionary with
Lazy to ensure the factory runs exactly once per key."
```

---

### Task 1.7: Fix RegisteredHotkey WM_QUIT not received

**Files:**
- Modify: `src/Darkraise/Automation/Input/RegisteredHotkey.cs` (line 118, line 145)

**Context:** `GetMessageW` filters on `hwnd`, but `WM_QUIT` is a thread message (requires `hwnd=0`). The background thread never exits.

- [ ] **Step 1: Change GetMessageW to receive thread messages**

```csharp
// BEFORE (line 118):
while (_running && NativeMethods.GetMessageW(out var msg, hwnd, 0, 0) > 0)

// AFTER:
while (_running && NativeMethods.GetMessageW(out var msg, 0, 0, 0) > 0)
{
    if (msg.hwnd == hwnd || msg.hwnd == IntPtr.Zero)
    {
        NativeMethods.TranslateMessage(ref msg);
        NativeMethods.DispatchMessageW(ref msg);
    }
}
```

- [ ] **Step 2: Build**

Run: `dotnet build src/Darkraise/Darkraise.csproj`
Expected: Build succeeds.

- [ ] **Step 3: Commit**

```bash
git add src/Darkraise/Automation/Input/RegisteredHotkey.cs
git commit -m "fix(automation): receive WM_QUIT in RegisteredHotkey message loop

GetMessageW with hwnd filter missed WM_QUIT (a thread message). Changed
to hwnd=0 to receive all thread messages, then filter dispatch."
```

---

### Task 1.8: Fix BusinessActionsRegistration multi-context matching

**Files:**
- Modify: `src/Darkraise/Business/Actions/BusinessActionsRegistration.cs` (lines 107–122)
- Test: `tests/Darkraise.Tests/Business/BusinessActionsRegistrationTests.cs` (new)

**Context:** `IsSubclassOfGeneric` compares open generic definitions, so `AddBusinessActions<Context1>` also registers actions for `Business<Context2>`. Must compare the closed generic or check generic arguments.

- [ ] **Step 1: Write a failing test**

```csharp
[Fact]
public void AddBusinessActions_WithMultipleContexts_RegistersOnlyMatchingContext()
{
    var container = new ServiceContainer();
    container.AddBusinessActions<ContextA>(typeof(ContextAAction).Assembly);

    // ContextBAction should NOT be registered
    var handler = container.GetService<ContextBAction>();
    Assert.Null(handler);
}
```

- [ ] **Step 2: Run test to verify it fails**

Expected: FAIL — `ContextBAction` is incorrectly registered.

- [ ] **Step 3: Fix the generic comparison**

```csharp
// BEFORE:
if (current.IsGenericType && current.GetGenericTypeDefinition() == genericBase.GetGenericTypeDefinition())
    return true;

// AFTER:
if (current.IsGenericType
    && current.GetGenericTypeDefinition() == typeof(Business<>)
    && current.GetGenericArguments()[0] == typeof(TContext))
    return true;
```

Where `TContext` is threaded through from the calling `AddBusinessActions<TContext>` method.

- [ ] **Step 4: Run test to verify it passes**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "AddBusinessActions_WithMultipleContexts" -v n`
Expected: PASS

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Business/Actions/BusinessActionsRegistration.cs tests/Darkraise.Tests/Business/BusinessActionsRegistrationTests.cs
git commit -m "fix(business): scope AddBusinessActions to the correct TContext

IsSubclassOfGeneric compared open generic definitions, causing
AddBusinessActions<Context1> to also register actions belonging to
Business<Context2>. Now checks the closed generic argument."
```

---

## Phase 2: Important Correctness Issues

These are real bugs or unsafe patterns that affect specific scenarios but are less likely to bite than Phase 1.

---

### Task 2.1: Fix RecurringJobScheduler drift

**Files:**
- Modify: `src/Darkraise/Jobs/Server/RecurringJobScheduler.cs` (lines 106–108)

**Context:** `GetNextOccurrence(now)` should anchor on the scheduled fire time to avoid drift when the scheduler poll is delayed. Guard against null `NextExecutionAt` for newly registered jobs.

- [ ] **Step 1: Change the base time for next occurrence calculation with null guard**

```csharp
// BEFORE:
recurring.NextExecutionAt = cron.GetNextOccurrence(now);

// AFTER:
var baseTime = recurring.NextExecutionAt ?? now;
recurring.NextExecutionAt = cron.GetNextOccurrence(baseTime);
```

- [ ] **Step 2: Build and run job tests**

Run: `dotnet build src/Darkraise/Darkraise.csproj && dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "Job" -v n`
Expected: All PASS

- [ ] **Step 3: Commit**

```bash
git add src/Darkraise/Jobs/Server/RecurringJobScheduler.cs
git commit -m "fix(jobs): compute next cron occurrence from scheduled time, not wall clock

Using DateTime.UtcNow caused drift when the scheduler poll was delayed.
Now anchors to the previous NextExecutionAt value."
```

---

### Task 2.2: Fix Clipboard.DeferRestore race condition

**Files:**
- Modify: `src/Darkraise/Automation/Input/Clipboard.cs` (lines 68–85)

**Context:** Re-reads `_restoreCts` from shared field after exchange. Concurrent caller can dispose the CTS before use.

- [ ] **Step 1: Capture local reference at exchange point**

```csharp
// BEFORE:
var oldCts = Interlocked.Exchange(ref _restoreCts, new CancellationTokenSource());
oldCts?.Cancel();
oldCts?.Dispose();
var cts = _restoreCts!;  // re-reads shared field — RACE

// AFTER:
var newCts = new CancellationTokenSource();
var oldCts = Interlocked.Exchange(ref _restoreCts, newCts);
oldCts?.Cancel();
oldCts?.Dispose();
var cts = newCts;  // use local reference
```

- [ ] **Step 2: Build**

Run: `dotnet build src/Darkraise/Darkraise.csproj`

- [ ] **Step 3: Commit**

```bash
git add src/Darkraise/Automation/Input/Clipboard.cs
git commit -m "fix(automation): capture CTS from local ref in Clipboard.DeferRestore

Re-reading _restoreCts after Interlocked.Exchange allowed a concurrent
caller to dispose the CTS before this thread used it."
```

---

### Task 2.3: Fix non-atomic file writes in Settings and AppConfig

**Files:**
- Modify: `src/Darkraise/Settings/ApplicationSettings.cs` (lines 52–53, 75–76)
- Modify: `src/Darkraise/Configurations/AppConfig.cs` (line 69)

**Context:** Direct `File.WriteAllText` risks corruption on crash. Use write-to-temp-then-move (same pattern `FileJobStorage` already uses).

- [ ] **Step 1: Add atomic write helper or inline the pattern**

In `ApplicationSettings.Save()` and `SaveAsync()`:

```csharp
// BEFORE:
File.WriteAllText(_filePath, content, Encoding.UTF8);

// AFTER:
var tempPath = _filePath + ".tmp";
File.WriteAllText(tempPath, content, Encoding.UTF8);
File.Move(tempPath, _filePath, overwrite: true);
```

Apply the same in `AppConfig.Save()`.

- [ ] **Step 2: Build**

Run: `dotnet build src/Darkraise/Darkraise.csproj`

- [ ] **Step 3: Commit**

```bash
git add src/Darkraise/Settings/ApplicationSettings.cs src/Darkraise/Configurations/AppConfig.cs
git commit -m "fix(settings): use atomic write-to-temp-then-move for persistence

A crash mid-write left a partially written file. Now writes to .tmp
first and atomically renames, matching FileJobStorage's pattern."
```

---

### Task 2.4: Fix MiddlewarePipeline thread safety

**Files:**
- Modify: `src/Darkraise/Net/Http/Middleware/MiddlewarePipeline.cs`

**Context:** Mutable `List<T>` on a singleton `RestClient` with no synchronization.

- [ ] **Step 1: Replace List with ImmutableList or lock-in at construction**

Option A (immutable):
```csharp
private ImmutableList<Func<...>> _requestMiddlewares = ImmutableList<Func<...>>.Empty;

public void AddRequest(Func<...> middleware)
{
    ImmutableInterlocked.Update(ref _requestMiddlewares, list => list.Add(middleware));
}
```

Option B (freeze after first use): Add a `_frozen` flag set on first `Execute`, throw if `Add*` called after.

- [ ] **Step 2: Build and run REST tests**

Run: `dotnet build src/Darkraise/Darkraise.csproj && dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "Rest" -v n`

- [ ] **Step 3: Commit**

```bash
git add src/Darkraise/Net/Http/Middleware/MiddlewarePipeline.cs
git commit -m "fix(http): make MiddlewarePipeline thread-safe for singleton RestClient

Replaced mutable List<T> with ImmutableList to prevent data races when
middleware is registered while requests are in-flight."
```

---

### Task 2.5: Fix GitCommand.ExecuteAsync missing WaitForExit flush

**Files:**
- Modify: `src/Darkraise/Git/GitCommand.cs` (line ~157)

**Context:** .NET docs require a second `process.WaitForExit()` (no args) after `WaitForExitAsync` to flush async output/error events.

- [ ] **Step 1: Add the synchronous flush call**

```csharp
await process.WaitForExitAsync(cancellationToken);
process.WaitForExit(); // flush OutputDataReceived/ErrorDataReceived
```

- [ ] **Step 2: Build**

Run: `dotnet build src/Darkraise/Darkraise.csproj`

- [ ] **Step 3: Commit**

```bash
git add src/Darkraise/Git/GitCommand.cs
git commit -m "fix(git): add WaitForExit() flush after WaitForExitAsync

.NET requires a synchronous WaitForExit() call to ensure all
OutputDataReceived/ErrorDataReceived events are flushed."
```

---

### Task 2.6: Fix SimpleFileSink.Dispose thread safety

**Files:**
- Modify: `src/Darkraise/Logging/SimpleFileSink.cs` (lines 127–138)

**Context:** Non-atomic `_disposed` check. Use `Interlocked.Exchange` matching `SimpleLogger`'s pattern.

- [ ] **Step 1: Change `_disposed` from `volatile bool` to `int`, use Interlocked**

```csharp
// BEFORE:
private volatile bool _disposed;
public void Dispose()
{
    if (_disposed) return;
    lock (_lock) { _disposed = true; ... }
}

// AFTER:
private int _disposed;
public void Dispose()
{
    if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
    lock (_lock) { ... }
}
```

Update any `if (_disposed)` reads to `if (Volatile.Read(ref _disposed) != 0)`.

- [ ] **Step 2: Build**

Run: `dotnet build src/Darkraise/Darkraise.csproj`

- [ ] **Step 3: Commit**

```bash
git add src/Darkraise/Logging/SimpleFileSink.cs
git commit -m "fix(logging): use Interlocked.Exchange for SimpleFileSink.Dispose

Matching SimpleLogger's correct pattern. The previous volatile bool
allowed double-entry under concurrent Dispose calls."
```

---

### Task 2.7: Fix OverlayDialogHost static Current overwrite

**Files:**
- Modify: `src/Darkraise.WpfEx/Dialogs/OverlayDialogHost.cs` (lines 412–418)

- [ ] **Step 1: Throw on duplicate host registration**

```csharp
private void OnLoaded(object sender, RoutedEventArgs e)
{
    if (Current is not null && Current != this)
        throw new InvalidOperationException(
            "Only one OverlayDialogHost may be active at a time. " +
            "Remove the existing host before adding a new one.");
    Current = this;
}
```

- [ ] **Step 2: Build**

Run: `dotnet build src/Darkraise.WpfEx/Darkraise.WpfEx.csproj`

- [ ] **Step 3: Commit**

```bash
git add src/Darkraise.WpfEx/Dialogs/OverlayDialogHost.cs
git commit -m "fix(wpf): throw on duplicate OverlayDialogHost registration

Static Current was silently overwritten by a second host instance,
hijacking all dialog routing."
```

---

### Task 2.8: Fix Telegram HTTP timeout enforcement

**Files:**
- Modify: `src/Darkraise/Telegram/TelegramBotClient.cs` (constructor)

- [ ] **Step 1: Enforce HTTP timeout > polling timeout + buffer**

```csharp
// In constructor, after resolving options:
var minTimeout = TimeSpan.FromSeconds(
    pollingOptions.Timeout + TelegramConstants.HttpTimeoutBuffer);
if (options.Timeout < minTimeout)
    options.Timeout = minTimeout;
```

- [ ] **Step 2: Build**

Run: `dotnet build src/Darkraise/Darkraise.csproj`

- [ ] **Step 3: Commit**

```bash
git add src/Darkraise/Telegram/TelegramBotClient.cs
git commit -m "fix(telegram): enforce HTTP timeout > polling timeout + buffer

A caller could set TelegramBotOptions.Timeout < polling timeout,
causing TaskCanceledException on every poll cycle."
```

---

### Task 2.9: Fix RouteTracer and PingWatcher Dispose patterns

**Files:**
- Modify: `src/Darkraise/Net/Routing/RouteTracer.cs` (lines 265–278)
- Modify: `src/Darkraise/Net/Watching/PingWatcher.cs` (lines 168–178)

- [ ] **Step 1: Implement IAsyncDisposable on both, await pending tasks**

For both classes, add:
```csharp
public async ValueTask DisposeAsync()
{
    await StopAsync();
    // existing cleanup...
}
```

Keep synchronous `Dispose` as a fallback that calls `StopAsync().GetAwaiter().GetResult()` with a comment explaining the limitation.

- [ ] **Step 2: Build**

Run: `dotnet build src/Darkraise/Darkraise.csproj`

- [ ] **Step 3: Commit**

```bash
git add src/Darkraise/Net/Routing/RouteTracer.cs src/Darkraise/Net/Watching/PingWatcher.cs
git commit -m "fix(net): implement IAsyncDisposable on RouteTracer and PingWatcher

Dispose was killing Ping objects while SendPingAsync was in-flight.
Now awaits pending tasks via StopAsync before disposing resources."
```

---

### Task 2.10: Fix DarkraiseScreen.RunBlockUITask(Task) hot-task overloads

**Files:**
- Modify: `src/Darkraise.WpfEx/ViewModels/DarkraiseScreen.cs` (lines 218–233)

- [ ] **Step 1: Mark Task-accepting overloads as obsolete**

```csharp
[Obsolete("Use RunBlockUITask(Func<Task>) instead. This overload accepts an already-started task, so IsBusy is not set before work begins.")]
protected async Task RunBlockUITask(Task task) { ... }

[Obsolete("Use RunBlockUITask(Func<Task<T>>) instead.")]
protected async Task<T> RunBlockUITask<T>(Task<T> task) { ... }
```

- [ ] **Step 2: Update internal callers to use the Func overloads**

In `ListViewModelBase.RefreshData`:
```csharp
// BEFORE:
await RunBlockUITask(GetDataSourceAsync(page));

// AFTER:
await RunBlockUITask(() => GetDataSourceAsync(page));
```

- [ ] **Step 3: Build**

Run: `dotnet build src/Darkraise.WpfEx/Darkraise.WpfEx.csproj`

- [ ] **Step 4: Commit**

```bash
git add src/Darkraise.WpfEx/ViewModels/DarkraiseScreen.cs src/Darkraise.WpfEx/ViewModels/ListViewModelBase.cs
git commit -m "fix(wpf): deprecate RunBlockUITask(Task) hot-task overloads

IsBusy was not set before work began because the task was already
started. Internal callers migrated to Func<Task> overloads."
```

---

### Task 2.11: Fix AppConfig constructor missing JsonException handling

**Files:**
- Modify: `src/Darkraise/Configurations/AppConfig.cs` (lines 55–58)

- [ ] **Step 1: Catch JsonException and fall back to defaults**

```csharp
try
{
    var json = File.ReadAllText(filePath);
    Settings = JsonSerializer.Deserialize<T>(json) ?? new T();
}
catch (JsonException)
{
    Settings = new T();
}
catch (FileNotFoundException)
{
    Settings = new T();
}
```

- [ ] **Step 2: Build**

Run: `dotnet build src/Darkraise/Darkraise.csproj`

- [ ] **Step 3: Commit**

```bash
git add src/Darkraise/Configurations/AppConfig.cs
git commit -m "fix(config): handle corrupted JSON in AppConfig constructor

A corrupted config file threw JsonException instead of falling back
to defaults, inconsistent with ApplicationSettings.Load() behavior."
```

---

## Phase 3: Design Simplifications

These reduce code complexity and maintenance burden without changing external behavior.

---

### Task 3.1: Eliminate reflection in Dispatcher

**Files:**
- Modify: `src/Darkraise/Business/Cqrs/Dispatcher.cs`

**Context:** Replace `MethodCache` + reflection + `TargetInvocationException` unwrapping with direct interface casts. The `IDispatcher` method names are `Query`, `Execute`, `Execute<TResult>` (NOT `QueryAsync`/`ExecuteAsync` — see `IDispatcher.cs`). The generic type arguments are known at the call site.

- [ ] **Step 1: Replace reflection dispatch with direct cast using `dynamic`**

```csharp
// BEFORE (Query<TResult> at line 26):
public async Task<TResult> Query<TResult>(IQuery<TResult> query, CancellationToken cancellationToken = default)
{
    var queryType = query.GetType();
    var handlerType = typeof(IQueryHandler<,>).MakeGenericType(queryType, typeof(TResult));
    var handler = _resolver.GetRequiredService(handlerType);
    var method = MethodCache.GetOrAdd(handlerType, t => t.GetMethod(nameof(IQueryHandler<IQuery<object>, object>.Handle))!);
    // ... reflection invoke + TargetInvocationException unwrapping ...
}

// AFTER:
public Task<TResult> Query<TResult>(IQuery<TResult> query, CancellationToken cancellationToken = default)
{
    ArgumentNullException.ThrowIfNull(query);
    // dynamic dispatch resolves the concrete TQuery at runtime via the DLR
    return DispatchQuery<TResult>((dynamic)query, cancellationToken);
}

private Task<TResult> DispatchQuery<TResult>(dynamic query, CancellationToken cancellationToken)
    => DispatchQueryTyped(query, cancellationToken);

private async Task<TResult> DispatchQueryTyped<TQuery, TResult>(TQuery query, CancellationToken cancellationToken)
    where TQuery : IQuery<TResult>
{
    var handler = _resolver.GetRequiredService<IQueryHandler<TQuery, TResult>>();
    return await handler.Handle(query, cancellationToken);
}
```

Apply the same pattern to `Execute(ICommand)` and `Execute<TResult>(ICommand<TResult>)`. Wrap `RuntimeBinderException` in a descriptive `InvalidOperationException("No handler registered for {type}")`.

Remove `MethodCache`, `TargetInvocationException` unwrapping code, and the `System.Reflection` using.

**Note:** `dynamic` dispatch may throw `RuntimeBinderException` with opaque messages if binding fails. Wrap in a try/catch that provides a clear "No handler registered" error matching the current behavior.

- [ ] **Step 2: Run all CQRS tests**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "Cqrs|Dispatcher|Query|Command" -v n`

- [ ] **Step 3: Commit**

```bash
git add src/Darkraise/Business/Cqrs/Dispatcher.cs
git commit -m "refactor(cqrs): replace reflection dispatch with dynamic interface cast

Eliminates MethodCache, TargetInvocationException unwrapping, and the
risk of explicit interface implementation breakage. Uses dynamic
dispatch to bridge the erased type to the concrete generic."
```

---

### Task 3.2: Extract shared HandlerBase<TContext>

**Files:**
- Create: `src/Darkraise/Business/HandlerBase.cs`
- Modify: `src/Darkraise/Business/Cqrs/CommandHandler.cs`
- Modify: `src/Darkraise/Business/Cqrs/QueryHandler.cs`
- Modify: `src/Darkraise/Business/Actions/Business.cs`

**Context:** All four handler types duplicate interceptor registration, `_disposed` flag, `SaveChangesAsync`, and `Dispose` pattern.

- [ ] **Step 1: Create HandlerBase<TContext>**

```csharp
namespace Darkraise.Business;

public abstract class HandlerBase<TContext>(TContext context) : IDisposable
    where TContext : IBoundedContext
{
    private readonly TContext _context = context;
    private int _interceptorsRegistered;

    protected TContext Context => _context;

    protected IRepository<TEntity> Repository<TEntity>(bool includeArchive = false)
        where TEntity : class
        => _context.Set<TEntity>(includeArchive);

    protected IRepository<TEntity> ReadOnlyRepository<TEntity>(bool includeArchive = false)
        where TEntity : class
        => _context.SetReadOnly<TEntity>(includeArchive);

    protected async Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        EnsureInterceptorsRegistered();
        return await _context.SaveChangesAsync(cancellationToken);
    }

    private void EnsureInterceptorsRegistered() { /* shared logic from existing handlers */ }

    public void Dispose() { /* simplified — no unmanaged resources, no full Dispose pattern */ }
}
```

- [ ] **Step 2: Refactor CommandHandler, QueryHandler, Business.Action to inherit**

Each becomes a thin shell:
```csharp
public abstract class CommandHandler<TContext, TCommand>(TContext context)
    : HandlerBase<TContext>(context), ICommandHandler<TCommand>, IDisposable
    where TContext : IBoundedContext
    where TCommand : ICommand
{
    public abstract Task Handle(TCommand command, CancellationToken cancellationToken = default);
}
```

- [ ] **Step 3: Build and run all tests**

Run: `dotnet build src/Darkraise/Darkraise.csproj && dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -v n`

- [ ] **Step 4: Commit**

```bash
git add src/Darkraise/Business/HandlerBase.cs src/Darkraise/Business/Cqrs/CommandHandler.cs src/Darkraise/Business/Cqrs/QueryHandler.cs src/Darkraise/Business/Actions/Business.cs
git commit -m "refactor(business): extract shared HandlerBase<TContext>

Deduplicated interceptor registration, SaveChangesAsync, and Dispose
pattern across CommandHandler, QueryHandler, and Business.Action."
```

---

### Task 3.3: Add IAsyncDisposable to IServiceScope

**Files:**
- Modify: `src/Darkraise/DependencyInjection/IServiceScope.cs`

- [ ] **Step 1: Extend IServiceScope**

```csharp
public interface IServiceScope : IDisposable, IAsyncDisposable
{
    IServiceResolver ServiceProvider { get; }
}
```

- [ ] **Step 2: Build**

Run: `dotnet build src/Darkraise/Darkraise.csproj`

- [ ] **Step 3: Commit**

```bash
git add src/Darkraise/DependencyInjection/IServiceScope.cs
git commit -m "refactor(di): add IAsyncDisposable to IServiceScope

Callers using 'await using' on IServiceScope now correctly dispose
async-only singletons without blocking."
```

---

### Task 3.4: Simplify ListViewModelBase.UpdatePagination

**Files:**
- Modify: `src/Darkraise.WpfEx/ViewModels/ListViewModelBase.cs` (lines 110–117)

- [ ] **Step 1: Update existing instance instead of replacing**

```csharp
// BEFORE:
private void UpdatePagination(int totalPages)
{
    if (Pagination is not null) Pagination.CurrentPageChanged -= OnPageChanged;
    Pagination = new PaginationViewModel(1, totalPages, OnPageChanged);
    Pagination.CurrentPageChanged += OnPageChanged;
}

// AFTER:
private void UpdatePagination(int totalPages)
{
    if (Pagination is null)
    {
        Pagination = new PaginationViewModel(1, totalPages, OnPageChanged);
        Pagination.CurrentPageChanged += OnPageChanged;
    }
    else
    {
        Pagination.TotalPages = totalPages;
    }
}
```

- [ ] **Step 2: Build**

Run: `dotnet build src/Darkraise.WpfEx/Darkraise.WpfEx.csproj`

- [ ] **Step 3: Commit**

```bash
git add src/Darkraise.WpfEx/ViewModels/ListViewModelBase.cs
git commit -m "refactor(wpf): update PaginationViewModel in-place instead of replacing

Avoids unnecessary object allocation and binding rebuild on every
TotalPage change."
```

---

### Task 3.5: Consolidate ActionResult<T> and OperationResult<T>

**Files:**
- Modify: `src/Darkraise/ActionResult.cs` (add `[Obsolete]`)
- Modify: all consumers of `ActionResult` (migrate to `OperationResult`)

**Context:** Both represent "did this succeed + optional data + error message" with trivial differences. Keep `OperationResult` (record, modern), mark `ActionResult` as obsolete.

- [ ] **Step 1: Add [Obsolete] to ActionResult**

```csharp
[Obsolete("Use OperationResult<T> instead. ActionResult will be removed in a future version.")]
public class ActionResult { ... }

[Obsolete("Use OperationResult<T> instead.")]
public class ActionResult<T> : ActionResult { ... }
```

- [ ] **Step 2: Build (expect warnings from consumers)**

Run: `dotnet build "D:/Repositories/Personal/darkraise-framework/Darkraise Framework.slnx"`
Note the warning locations — these are the files to migrate in subsequent PRs.

- [ ] **Step 3: Commit**

```bash
git add src/Darkraise/ActionResult.cs
git commit -m "refactor: mark ActionResult<T> as obsolete in favor of OperationResult<T>

Both types serve the same purpose. OperationResult (record) is the
canonical result type going forward."
```

---

### Task 3.6: Mark TaskHelper.RunSync as obsolete

**Files:**
- Modify: `src/Darkraise/Helpers/TaskHelper.cs`

- [ ] **Step 1: Add [Obsolete] attribute**

```csharp
[Obsolete("Sync-over-async deadlocks on STA threads (WPF UI thread). Make the caller async instead.")]
public static TResult RunSync<TResult>(Func<Task<TResult>> func) { ... }

[Obsolete("Sync-over-async deadlocks on STA threads (WPF UI thread). Make the caller async instead.")]
public static void RunSync(Func<Task> func) { ... }
```

- [ ] **Step 2: Build**

Run: `dotnet build src/Darkraise/Darkraise.csproj`

- [ ] **Step 3: Commit**

```bash
git add src/Darkraise/Helpers/TaskHelper.cs
git commit -m "refactor: mark TaskHelper.RunSync as obsolete

Classic sync-over-async deadlock on STA threads. Callers should be
made async instead."
```

---

## Phase 4: Redesign Candidates

These are structural changes that improve the framework's extensibility and correctness for broader use cases.

---

### Task 4.1: Make tracking interfaces generic for user-id type

**Files:**
- Modify: `src/Darkraise/Entities/Tracking/ITrackCreatedBy.cs`
- Modify: `src/Darkraise/Entities/Tracking/ITrackUpdatedBy.cs`
- Modify: `src/Darkraise/Entities/Tracking/ITrackDeletedBy.cs`
- Modify: `src/Darkraise/Entities/IUserContext.cs`
- Modify: `src/Darkraise/Business/Audit/AuditInterceptor.cs`

**Context:** All tracking interfaces hardcode `int`. Applications with `Guid`/`string` user IDs cannot use these.

- [ ] **Step 1: Add generic versions alongside existing interfaces**

```csharp
public interface ITrackCreatedBy<TUserId>
{
    TUserId? CreatedBy { get; set; }
}

// Keep non-generic as : ITrackCreatedBy<int> for backward compat
public interface ITrackCreatedBy : ITrackCreatedBy<int> { }
```

Same for `ITrackUpdatedBy`, `ITrackDeletedBy`, `IUserContext`.

- [ ] **Step 2: Update AuditInterceptor to use generic tracking interfaces**

- [ ] **Step 3: Build entire solution**

Run: `dotnet build "D:/Repositories/Personal/darkraise-framework/Darkraise Framework.slnx"`

- [ ] **Step 4: Commit**

```bash
git add src/Darkraise/Entities/Tracking/ src/Darkraise/Entities/IUserContext.cs src/Darkraise/Business/Audit/AuditInterceptor.cs
git commit -m "feat(entities): make tracking interfaces generic for user-id type

Added ITrackCreatedBy<TUserId>, ITrackUpdatedBy<TUserId>,
ITrackDeletedBy<TUserId>, IUserContext<TUserId>. Non-generic versions
remain as : ITrackCreatedBy<int> for backward compatibility."
```

---

### Task 4.2: Redesign RateLimiter with immutable tracking and single-fetch

**Files:**
- Modify: `src/Darkraise/RateLimitation/RateLimiter.cs`
- Modify: `src/Darkraise/RateLimitation/TrackingClient.cs`
- Modify: `src/Darkraise/RateLimitation/LimitTrackingObject.cs`

**Context:** `UseAsync` double-fetches tracking data. `TrackingClient` mutates cached objects in-place. `LimitTrackingObject` should be immutable.

- [ ] **Step 1: Make LimitTrackingObject a record with init properties**

```csharp
public record LimitTrackingObject
{
    public string ServiceId { get; init; } = string.Empty;
    public int Limit { get; init; }
    public int CurrentUsage { get; init; }
    // ...
}
```

- [ ] **Step 2: Fix TrackingClient to create new instances instead of mutating**

```csharp
public async Task UpdateUsageCountAsync(string serviceId, int usageCount, CancellationToken ct)
{
    var current = await GetUsageAsync(serviceId, ct);
    var updated = current with { CurrentUsage = usageCount };
    // update cache with new instance
    await _cache.Set(serviceId, updated);
    await _dataProvider.UpdateTrackingDataAsync(updated, ct);
}
```

- [ ] **Step 3: Simplify RateLimiter.UseAsync to single fetch**

```csharp
public async Task UseAsync(string serviceId, int count, CancellationToken ct)
{
    var trackingData = await _client.GetUsageAsync(serviceId, ct);
    var newUsage = trackingData.CurrentUsage + count;
    if (newUsage > trackingData.Limit)
        throw new InvalidOperationException("Rate limit exceeded");
    await _client.UpdateUsageCountAsync(serviceId, newUsage, ct);
}
```

- [ ] **Step 4: Build**

Run: `dotnet build src/Darkraise/Darkraise.csproj`

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/RateLimitation/
git commit -m "refactor(rate-limit): immutable tracking objects, single-fetch UseAsync

LimitTrackingObject is now a record with init properties.
TrackingClient creates new instances instead of mutating cached objects.
UseAsync performs a single fetch instead of redundant double-fetch."
```

---

### Task 4.3: Extract Darkraise.Api.DataProvider to separate project

**Files:**
- Create: `src/Darkraise.Api.DataProvider/Darkraise.Api.DataProvider.csproj`
- Move: `src/Darkraise.Api/Extensions/DataProviderExtensions.cs` → `src/Darkraise.Api.DataProvider/`
- Modify: `src/Darkraise.Api/Darkraise.Api.csproj` (remove EFCore reference)
- Modify: `Darkraise Framework.slnx` (add new project)

**Context:** `Darkraise.Api` has a hard dependency on `Darkraise.DataProvider.EFCore`. API projects without a database must carry EF Core transitively.

- [ ] **Step 1: Create the new project**

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
    <LangVersion>latest</LangVersion>
  </PropertyGroup>
  <ItemGroup>
    <ProjectReference Include="..\Darkraise.Api\Darkraise.Api.csproj" />
    <ProjectReference Include="..\Darkraise.DataProvider.EFCore\Darkraise.DataProvider.EFCore.csproj" />
  </ItemGroup>
</Project>
```

- [ ] **Step 2: Move DataProviderExtensions.cs and related files**

- [ ] **Step 3: Remove EFCore reference from Darkraise.Api.csproj**

- [ ] **Step 4: Also make CreateBoundedContext internal static in DataProviderRegistration and call from the new project** (fixes the duplication from Task 3 of the project structure review)

- [ ] **Step 5: Build entire solution**

Run: `dotnet build "D:/Repositories/Personal/darkraise-framework/Darkraise Framework.slnx"`

- [ ] **Step 6: Commit**

```bash
git add src/Darkraise.Api.DataProvider/ src/Darkraise.Api/Darkraise.Api.csproj src/Darkraise.DataProvider.EFCore/DataProviderRegistration.cs "Darkraise Framework.slnx"
git commit -m "refactor(api): extract DataProvider extensions to Darkraise.Api.DataProvider

Darkraise.Api no longer transitively requires EF Core. Applications
that need data provider integration reference the new project."
```

---

### Task 4.4: Fix WPF theme resource patterns

**Files:**
- Modify: `src/Darkraise.WpfEx/Themes/Controls/Button.xaml` (line 73)
- Modify: `src/Darkraise.WpfEx/Themes/Controls/DataGrid.xaml` (lines 364–378)

- [ ] **Step 1: Change Button template to StaticResource**

```xml
<!-- BEFORE: -->
<Setter Property="Template" Value="{DynamicResource Darkraise.Template.Button}" />

<!-- AFTER: -->
<Setter Property="Template" Value="{StaticResource Darkraise.Template.Button}" />
```

- [ ] **Step 2: Remove redundant inline MergedDictionaries from DataGrid template**

Remove the six `<ResourceDictionary Source="..."/>` entries from the `Border.Resources` in the DataGrid template — `Theme.xaml` already merges all of them at the application level.

- [ ] **Step 3: Build and test ThemeDemo**

Run: `dotnet build src/Darkraise.WpfEx/Darkraise.WpfEx.csproj && dotnet build samples/Darkraise.ThemeDemo/Darkraise.ThemeDemo.csproj`

- [ ] **Step 4: Commit**

```bash
git add src/Darkraise.WpfEx/Themes/Controls/Button.xaml src/Darkraise.WpfEx/Themes/Controls/DataGrid.xaml
git commit -m "perf(wpf): use StaticResource for Button template, remove DataGrid inline dictionaries

Button template is not theme-switchable (structural only), so
DynamicResource was unnecessary. DataGrid's six inline merged
dictionaries duplicated what Theme.xaml already provides."
```

---

## Phase 5: Housekeeping

Quick wins that improve consistency and remove dead code.

---

### Task 5.1: Fix project configuration inconsistencies

**Files:**
- Modify: `tests/Darkraise.Tests/Darkraise.Tests.csproj` (add `LangVersion`)
- Modify: `samples/Darkraise.AutomationHelper/Darkraise.AutomationHelper.csproj` (remove `AllowUnsafeBlocks`)
- Modify: `Darkraise Framework.slnx` (add `Darkraise.WpfEx.MaterialDesign`)

- [ ] **Step 1: Apply all three fixes**

- [ ] **Step 2: Build entire solution**

Run: `dotnet build "D:/Repositories/Personal/darkraise-framework/Darkraise Framework.slnx"`

- [ ] **Step 3: Commit**

```bash
git add tests/Darkraise.Tests/Darkraise.Tests.csproj samples/Darkraise.AutomationHelper/Darkraise.AutomationHelper.csproj "Darkraise Framework.slnx"
git commit -m "chore: fix LangVersion, AllowUnsafeBlocks, and missing project in solution

- Add LangVersion=latest to Darkraise.Tests.csproj
- Remove AllowUnsafeBlocks from AutomationHelper (policy violation)
- Add Darkraise.WpfEx.MaterialDesign to solution file"
```

---

### Task 5.2: Fix result type guideline violations

**Files:**
- Modify: `src/Darkraise/Mailing/SendResult.cs`
- Modify: `src/Darkraise/Translation/TranslationResult.cs`

- [ ] **Step 1: Change properties to init-only**

```csharp
// SendResult:
public bool Success { get; init; }
public string RawResponse { get; init; } = string.Empty;

// TranslationResult:
public string SourceText { get; init; } = sourceText;
public string? TargetText { get; init; } = targetText;
public string? Error { get; init; } = error;
```

- [ ] **Step 2: Build and fix any compilation errors from callers**

Run: `dotnet build "D:/Repositories/Personal/darkraise-framework/Darkraise Framework.slnx"`
Fix any callers that were using `set` — change to object initializer syntax.

- [ ] **Step 3: Commit**

```bash
git add src/Darkraise/Mailing/SendResult.cs src/Darkraise/Translation/TranslationResult.cs
git commit -m "style: use init-only properties on SendResult and TranslationResult

Aligns with project guideline: result types use { get; init; }."
```

---

### Task 5.3: Clean up dead code, misplaced extensions, and naming issues

**Files:**
- Modify: `src/Darkraise/Helpers/StringHelper.cs` (remove dead code, use `Random.Shared.GetItems`)
- Modify: `src/Darkraise/Helpers/UuidHelpers.cs` (move `IsUuid` to `StringExtensions`)
- Modify: `src/Darkraise/Extensions/CollectionExtensions.cs` (add `ICollection<T>.Count` fast path)
- Modify: `src/Darkraise/Extensions/DateTimeExtensions.cs` (fix midnight naming)
- Modify: `src/Darkraise/Extensions/StringExtensions.cs` (cache Regex in `GetStringsBetween`)
- Modify: `src/Darkraise/PaginationResult.cs` (remove commented-out code)

- [ ] **Step 1: Apply all six fixes**

For `StringHelper.RandomString`:
```csharp
public static string RandomString(int length)
    => new(Random.Shared.GetItems(Chars.AsSpan(), length));
```

For `CollectionExtensions.IsEmpty`:
```csharp
public static bool IsEmpty<T>(this IEnumerable<T>? collection) =>
    collection is null || (collection is ICollection<T> c ? c.Count == 0 : !collection.Any());
```

For `DateTimeExtensions`: rename `TodayMidnight` → `TodayEndOfDay`, `NextDayMidnight` → `TomorrowEndOfDay`, or change them to return `00:00:00` of the next day.

For `StringExtensions.GetStringsBetween`: use the same `ConcurrentDictionary` cache pattern as `ReplaceTokens`.

- [ ] **Step 2: Build and run all tests**

Run: `dotnet build "D:/Repositories/Personal/darkraise-framework/Darkraise Framework.slnx" && dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -v n`

- [ ] **Step 3: Commit**

```bash
git add src/Darkraise/Helpers/ src/Darkraise/Extensions/ src/Darkraise/PaginationResult.cs
git commit -m "chore: clean up dead code, fix naming, optimize extensions

- StringHelper: use Random.Shared.GetItems, remove dead code
- UuidHelpers: move IsUuid to StringExtensions
- CollectionExtensions: ICollection fast path for IsEmpty
- DateTimeExtensions: fix misleading midnight naming
- StringExtensions: cache Regex in GetStringsBetween
- PaginationResult: remove commented-out properties"
```

---

### Task 5.4: Add MemoryDC finalizer

**Files:**
- Modify: `src/Darkraise/AutomationApp/Internals/MemoryDC.cs`

- [ ] **Step 1: Add finalizer and GC.SuppressFinalize**

```csharp
~MemoryDC() => Dispose(false);

public void Dispose()
{
    Dispose(true);
    GC.SuppressFinalize(this);
}
```

- [ ] **Step 2: Build**

Run: `dotnet build src/Darkraise/Darkraise.csproj`

- [ ] **Step 3: Commit**

```bash
git add src/Darkraise/AutomationApp/Internals/MemoryDC.cs
git commit -m "fix(automation): add finalizer to MemoryDC to prevent GDI handle leaks

Missing finalizer caused GDI DC leaks when Dispose was not called."
```

---

### Task 5.5: Fix ListsDemoView.xaml missing ItemsSource binding

**Files:**
- Modify: `samples/Darkraise.ThemeDemo/Views/ListsDemoView.xaml` (line 75)

- [ ] **Step 1: Add ItemsSource binding**

```xml
<ListView ItemsSource="{Binding SampleUsers}" ...>
```

- [ ] **Step 2: Build**

Run: `dotnet build samples/Darkraise.ThemeDemo/Darkraise.ThemeDemo.csproj`

- [ ] **Step 3: Commit**

```bash
git add samples/Darkraise.ThemeDemo/Views/ListsDemoView.xaml
git commit -m "fix(demo): add missing ItemsSource binding to ListsDemoView ListView"
```

---

### Task 5.6: Remove or complete IniConfigFileProvider

**Files:**
- Modify or Delete: `src/Darkraise/Configurations/IniConfigFileProvider.cs`

**Context:** Marked `[Obsolete]`, throws `NotImplementedException`. Either remove it or implement it.

- [ ] **Step 1: Delete the file** (preferred — YAGNI)

- [ ] **Step 2: Build**

Run: `dotnet build src/Darkraise/Darkraise.csproj`

- [ ] **Step 3: Commit**

```bash
git add src/Darkraise/Configurations/IniConfigFileProvider.cs
git commit -m "chore(config): remove stub IniConfigFileProvider

Marked obsolete and threw NotImplementedException. Removed per YAGNI."
```

---

## Phase 6: Test Coverage (address largest gaps)

Prioritized by risk — the most complex untested subsystems first.

---

### Task 6.1: Add DataProvider.EFCore integration tests

**Files:**
- Create: `tests/Darkraise.Tests/DataProvider/BoundedContextTests.cs`
- Create: `tests/Darkraise.Tests/DataProvider/RepositoryTests.cs`
- Create: `tests/Darkraise.Tests/DataProvider/InterceptorTests.cs`

**Context:** Zero test coverage on the most complex subsystem. Use SQLite in-memory for fast tests.

- [ ] **Step 1: Add SQLite test dependency to Darkraise.Tests.csproj**

```xml
<PackageReference Include="Microsoft.EntityFrameworkCore.Sqlite" Version="..." />
<ProjectReference Include="..\..\src\Darkraise.DataProvider.EFCore.Sqlite\Darkraise.DataProvider.EFCore.Sqlite.csproj" />
```

- [ ] **Step 2: Write core BoundedContext tests**

Test: create context → add entity → save → query → verify. Test: interceptor fires on save. Test: soft delete filters. Test: concurrent save loop behavior.

- [ ] **Step 3: Run tests**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "BoundedContext|Repository|Interceptor" -v n`

- [ ] **Step 4: Commit**

```bash
git add tests/Darkraise.Tests/DataProvider/ tests/Darkraise.Tests/Darkraise.Tests.csproj
git commit -m "test(data): add BoundedContext, Repository, and Interceptor integration tests

Uses SQLite in-memory. Covers save loop, interceptor chain, soft
delete filtering, and basic CRUD operations."
```

---

### Task 6.2: Add ServiceContainer lifecycle and scope tests

**Files:**
- Create: `tests/Darkraise.Tests/DependencyInjection/ServiceContainerLifecycleTests.cs`

- [ ] **Step 1: Write lifecycle tests**

Test: singleton returns same instance. Test: transient returns new instance. Test: scoped returns same within scope, different across scopes. Test: disposing scope disposes scoped services. Test: disposing container disposes singletons. Test: circular dependency detection throws.

- [ ] **Step 2: Run tests**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "ServiceContainerLifecycle" -v n`

- [ ] **Step 3: Commit**

```bash
git add tests/Darkraise.Tests/DependencyInjection/ServiceContainerLifecycleTests.cs
git commit -m "test(di): add ServiceContainer lifecycle, scope, and disposal tests"
```

---

### Task 6.3: Add REST client tests

**Files:**
- Create: `tests/Darkraise.Tests/Net/Http/RestClientTests.cs`
- Create: `tests/Darkraise.Tests/Net/Http/RestRequestBuilderTests.cs`

- [ ] **Step 1: Write builder unit tests**

Test: query parameter construction. Test: header setting. Test: JSON body serialization. Test: bearer token attachment. Test: content factory pattern (after Task 1.5 fix). Test: retry policy configuration.

- [ ] **Step 2: Run tests**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "RestClient|RestRequest" -v n`

- [ ] **Step 3: Commit**

```bash
git add tests/Darkraise.Tests/Net/Http/
git commit -m "test(http): add RestClient and RestRequestBuilder unit tests"
```

---

### Task 6.4: Add Git module tests

**Files:**
- Create: `tests/Darkraise.Tests/Git/GitCommandTests.cs`
- Create: `tests/Darkraise.Tests/Git/GitRepositoryTests.cs`

- [ ] **Step 1: Write tests using a temp directory with `git init`**

Test: `Execute` returns correct exit code and output. Test: `ExecuteAsync` flushes output events (after Task 2.5 fix). Test: `GitWorkingDirectory.ScanAsync` finds repos. Test: `GitRepository.Open` on a valid repo.

- [ ] **Step 2: Run tests**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "GitCommand|GitRepository" -v n`

- [ ] **Step 3: Commit**

```bash
git add tests/Darkraise.Tests/Git/
git commit -m "test(git): add GitCommand and GitRepository tests"
```

---

## Phase 7: Deferred / Lower-Priority Items

Issues identified in the review but deferred from the main phases. Track as backlog; address when touching these modules.

---

### Task 7.1: Fix SMTP port 25 auto-detection

**Files:**
- Modify: `src/Darkraise/Mailing/DefaultSmtpClient.cs` (lines 349–358)

**Context:** `ResolveSocketType` with `SocketType == Auto` maps port 25 to `StartTls`, but bare port 25 SMTP relays typically don't support TLS.

- [ ] **Step 1: Fix the port switch**

```csharp
return options.Port switch
{
    465 => SmtpSocketType.ImplicitTls,
    587 => SmtpSocketType.StartTls,
    _ => SmtpSocketType.PlainText  // port 25 and others
};
```

- [ ] **Step 2: Build and run mailing tests**
- [ ] **Step 3: Commit**

---

### Task 7.2: Fix ScriptBase.ProcessStop sync-over-async

**Files:**
- Modify: `src/Darkraise/AutomationApp/Script/ScriptBase.cs` (line 288)

**Context:** `.Wait()` on `notifier.NotifyAsync(context)` blocks thread pool thread.

- [ ] **Step 1: Change ProcessStop to async Task, unwrap in ContinueWith**
- [ ] **Step 2: Build**
- [ ] **Step 3: Commit**

---

### Task 7.3: Fix ProxyService.Reset synchronous lock

**Files:**
- Modify: `src/Darkraise/Net/ProxyService.cs` (line 143)

**Context:** `_lock.Wait()` (synchronous) deadlocks on WPF UI thread. Make it `ResetAsync` with `await _lock.WaitAsync()`.

- [ ] **Step 1: Add ResetAsync, deprecate Reset**
- [ ] **Step 2: Build**
- [ ] **Step 3: Commit**

---

### Task 7.4: Fix TriggerManager busy-wait message loop

**Files:**
- Modify: `src/Darkraise/Automation/Triggers/TriggerManager.cs` (lines 99–110)

**Context:** `Run()` creates a background thread, then immediately `Join()`s it. The message loop uses `PeekMessageW` + `Thread.Sleep(10)` instead of blocking `GetMessageW`. Replace with proper `GetMessageW` blocking.

- [ ] **Step 1: Replace PeekMessage busy-wait with GetMessageW**
- [ ] **Step 2: Build**
- [ ] **Step 3: Commit**

---

### Task 7.5: Fix Osd.Dispose thread join

**Files:**
- Modify: `src/Darkraise/Automation/Os/Osd.cs` (lines 200–207)

**Context:** `Dispose()` nulls `_wndProc` without joining the thread. Add `_thread?.Join(TimeSpan.FromSeconds(2))` before nulling, matching `TrayIcon.Dispose()` pattern.

- [ ] **Step 1: Add thread join in Dispose**
- [ ] **Step 2: Build**
- [ ] **Step 3: Commit**

---

### Task 7.6: Fix IIncludableQuery to accept IEnumerable<T> instead of List<T>

**Files:**
- Modify: `src/Darkraise/DataProvider/Repository/IIncludeQuery.cs` (lines 14–17)

**Context:** Hard-coding `List<TProperty>` excludes `ICollection<T>`, `HashSet<T>`, and `IReadOnlyList<T>` navigation properties.

- [ ] **Step 1: Change to IEnumerable<TProperty>**
- [ ] **Step 2: Build**
- [ ] **Step 3: Commit**

---

### Task 7.7: Fix RestRequestBuilder duplicate query parameter handling

**Files:**
- Modify: `src/Darkraise/Net/Http/RestRequestBuilder.cs` (line 13)

**Context:** `Dictionary<string, string>` silently drops duplicate keys. Replace with `List<KeyValuePair<string, string>>` for multi-value support.

- [ ] **Step 1: Change to List<KeyValuePair>**
- [ ] **Step 2: Build and run REST tests**
- [ ] **Step 3: Commit**

---

### Task 7.8: Add ViewLocator cache clear inside lock

**Files:**
- Modify: `src/Darkraise.WpfEx/Mvvm/ViewLocator.cs` (lines 22–46)

**Context:** `_cache.Clear()` is called outside `_lock`, creating a window where stale null results are cached.

- [ ] **Step 1: Move _cache.Clear() inside the lock**
- [ ] **Step 2: Build**
- [ ] **Step 3: Commit**

---

### Task 7.9: Fix DarkraiseTheme static event subscription guard

**Files:**
- Modify: `src/Darkraise.WpfEx/DarkraiseTheme.cs` (lines 170–175)

**Context:** `_themeChangedSubscribed` is a plain `bool` with no synchronization. Use `Interlocked.CompareExchange`.

- [ ] **Step 1: Change to int + Interlocked**
- [ ] **Step 2: Build**
- [ ] **Step 3: Commit**

---

### Task 7.10: Fix Animate storyboard cleanup on Unloaded

**Files:**
- Modify: `src/Darkraise.WpfEx/Controls/Animate.cs` (lines 89–94)

**Context:** Storyboard not stopped on `Unloaded` — only on `OnVisualParentChanged`. Subscribe to `Unloaded` to stop the animation.

- [ ] **Step 1: Add Unloaded handler**
- [ ] **Step 2: Build**
- [ ] **Step 3: Commit**

---

### Task 7.11: Deduplicate CollectionViewModelBase.WithPagination

**Files:**
- Modify: `src/Darkraise.WpfEx/ViewModels/CollectionViewModelBase.cs` (lines 210–247)

**Context:** The nested `WithPagination` in `<TModel, TEditor>` redeclares identical `CurrentPage`/`TotalPages` from the outer `WithPagination`. Make inner inherit from outer.

- [ ] **Step 1: Refactor inner WithPagination to inherit outer**
- [ ] **Step 2: Build**
- [ ] **Step 3: Commit**

---

### Task 7.12: Add Darkraise.Logging.OpenTelemetry ILogSink implementation

**Files:**
- Create: `src/Darkraise.Logging.OpenTelemetry/OtlpLogSink.cs`

**Context:** No `ILogSink` implementation exists for OpenTelemetry. Applications using Darkraise's `ISimpleLogger` cannot forward to OpenTelemetry. Add an `OtlpLogSink : ILogSink` mirroring the `SerilogSink` pattern.

- [ ] **Step 1: Implement OtlpLogSink**
- [ ] **Step 2: Build**
- [ ] **Step 3: Commit**

---

## Phase Summary

| Phase | Focus | Tasks | Risk if skipped |
|-------|-------|-------|-----------------|
| **1** | Critical bugs | 8 tasks | Silent data loss, deadlocks, infinite threads |
| **2** | Important correctness | 11 tasks | Edge-case failures, resource leaks, crashes |
| **3** | Design simplifications | 6 tasks | Maintenance burden, code duplication |
| **4** | Redesign candidates | 4 tasks | Extensibility limitations, unnecessary coupling |
| **5** | Housekeeping | 6 tasks | Inconsistency, dead code, guideline violations |
| **6** | Test coverage | 4 tasks | Regressions in future changes |
| **7** | Deferred / backlog | 12 tasks | Edge cases, polish, completeness |

**Recommended execution order:** Phase 1 → Phase 2 → Phase 5 (quick wins) → Phase 3 → Phase 6 → Phase 4 → Phase 7 (as-needed).

Phase 5 is moved earlier because the tasks are trivial and reduce noise for subsequent phases.

**Cross-phase dependencies:**
- Task 6.3 (REST client tests) depends on Task 1.5 (content factory fix)
- Task 6.4 (Git tests) depends on Task 2.5 (WaitForExit flush)
- Task 4.3 (Api.DataProvider extraction) should come after Task 5.1 (solution file fix)
