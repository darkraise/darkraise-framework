using System.Reflection;

namespace Darkraise.AutomationApp;

public partial class ScriptBase
{
    private void PreStep(MethodInfo method, string? traceMessage = null, params object[] args)
    {
        if (!string.IsNullOrEmpty(traceMessage))
            ShowStatus(traceMessage, args);
        else if (Options.ShowDefaultStatusMessage)
            ShowStatus(method.Name);
    }

    protected void Step(Action action, string? traceMessage = null, params string[] args)
    {
        PreStep(action.Method, traceMessage, args);
        Token.WaitForCancelOrPause();
        action();
        Token.WaitForCancelOrPause();
    }

    protected void Step<T>(Action<T> action, T arg, string? traceMessage = null, params string[] args)
    {
        PreStep(action.Method, traceMessage, args);
        Token.WaitForCancelOrPause();
        action(arg);
        Token.WaitForCancelOrPause();
    }

    protected void Step<TArg1, TArg2>(
        Action<TArg1, TArg2> action,
        TArg1 arg1,
        TArg2 arg2,
        string? traceMessage = null,
        params string[] args
    )
    {
        PreStep(action.Method, traceMessage, args);
        Token.WaitForCancelOrPause();
        action(arg1, arg2);
        Token.WaitForCancelOrPause();
    }

    protected T Step<T>(Func<T> func, string? traceMessage = null, params object[] args)
    {
        PreStep(func.Method, traceMessage, args);
        Token.WaitForCancelOrPause();
        var result = func();
        Token.WaitForCancelOrPause();
        return result;
    }

    protected TResult Step<TArg, TResult>(
        Func<TArg, TResult> func,
        TArg arg,
        string? traceMessage = null,
        params string[] args
    )
    {
        PreStep(func.Method, traceMessage, args);
        Token.WaitForCancelOrPause();
        var result = func(arg);
        Token.WaitForCancelOrPause();
        return result;
    }

    protected TResult Step<TArg1, TArg2, TResult>(
        Func<TArg1, TArg2, TResult> func,
        TArg1 arg1,
        TArg2 arg2,
        string? traceMessage = null,
        params string[] args
    )
    {
        PreStep(func.Method, traceMessage, args);
        Token.WaitForCancelOrPause();
        var result = func(arg1, arg2);
        Token.WaitForCancelOrPause();
        return result;
    }

    protected TResult Step<TArg1, TArg2, TArg3, TResult>(
        Func<TArg1, TArg2, TArg3, TResult> func,
        TArg1 arg1,
        TArg2 arg2,
        TArg3 arg3,
        string? traceMessage = null,
        params string[] args
    )
    {
        PreStep(func.Method, traceMessage, args);
        Token.WaitForCancelOrPause();
        var result = func(arg1, arg2, arg3);
        Token.WaitForCancelOrPause();
        return result;
    }
}
