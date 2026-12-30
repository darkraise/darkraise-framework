using Darkraise.Scripting.Parsing;
using Darkraise.Scripting.Runtime;

namespace Darkraise.Scripting.Compiling;

// yield, yield* and for await. A frame that yields is resumed with a value and how it is resumed (ResumeMode): next()
// goes on, throw() throws there, and return() leaves through the finally blocks around it as a return statement does.
internal sealed partial class Compiler
{
    private bool InAsyncGenerator => _f.Node is { IsAsync: true, IsGenerator: true };

    private void EmitAwait()
    {
        Code.Emit(OpCode.Await, 1);
        Code.Emit(OpCode.AwaitResume, -1);
    }

    private void CompileYield(YieldExpression expression)
    {
        if (expression.Delegates)
        {
            if (InAsyncGenerator)
                CompileAsyncDelegation(expression);
            else
                CompileDelegation(expression);
            return;
        }
        if (expression.Argument is null)
            Code.Emit(OpCode.PushUndefined, 1);
        else
            CompileExpression(expression.Argument);
        Code.At(expression.Start);
        if (InAsyncGenerator)
        {
            EmitAwait();
            Code.Emit(OpCode.AsyncYield, 1);
            EmitAwaitReturned();
        }
        else
            Code.Emit(OpCode.Yield, 1);
        var resumed = new Emitter.Label();
        Code.Jump(OpCode.ResumeYield, -1, resumed, -1);
        EmitReturnValue();
        Code.Mark(resumed);
    }

    // The value given to an async generator's return() is awaited where the generator waits; a rejection is thrown there.
    private void EmitAwaitReturned()
    {
        var resumed = new Emitter.Label();
        Code.Jump(OpCode.JumpIfNotReturn, 0, resumed);
        Code.Emit(OpCode.Pop, -1);
        Code.Emit(OpCode.Await, 1);
        Code.Emit(OpCode.AwaitedReturn, 0);
        Code.Mark(resumed);
    }

    private void CompileDelegation(YieldExpression expression)
    {
        Expression iterable = expression.Argument!;
        CompileExpression(iterable);
        Code.At(SourceOffset(iterable));
        Code.Emit(OpCode.GetIterator, 0, SourceText(iterable), (int)IterableUse.Delegation);
        int iterator = _f.TakeRegister();
        Code.Emit(OpCode.StoreLocal, -1, iterator);
        EmitFirstResumption();
        var step = new Emitter.Label();
        var done = new Emitter.Label();
        var finished = new Emitter.Label();
        Code.Mark(step);
        Code.At(expression.Start);
        Code.Jump(OpCode.DelegateStep, 0, done, 0, iterator);
        Code.Emit(OpCode.YieldDelegate, 0);
        Code.Jump(OpCode.Jump, 0, step);
        Code.Mark(done);
        Code.Jump(OpCode.JumpIfFalse, -1, finished, -1);
        EmitReturnValue();
        Code.Mark(finished);
        _f.ReleaseRegister(iterator);
    }

    private void CompileAsyncDelegation(YieldExpression expression)
    {
        Expression iterable = expression.Argument!;
        CompileExpression(iterable);
        Code.At(SourceOffset(iterable));
        Code.Emit(OpCode.GetAsyncIterator, 0, SourceText(iterable));
        int iterator = _f.TakeRegister();
        int mode = _f.TakeRegister();
        Code.Emit(OpCode.StoreLocal, -1, iterator);
        EmitFirstResumption();
        var step = new Emitter.Label();
        var missing = new Emitter.Label();
        var done = new Emitter.Label();
        var finished = new Emitter.Label();
        Code.Mark(step);
        Code.At(expression.Start);
        Code.Jump(OpCode.AsyncDelegateCall, -1, missing, -1, iterator, mode);
        EmitAwait();
        Code.Jump(OpCode.AsyncDelegateResult, 0, done, 0, mode);
        Code.Emit(OpCode.AsyncYield, 1);
        EmitAwaitReturned();
        Code.Jump(OpCode.Jump, 0, step);
        // return() on an iterator without one: its value is awaited, then returned.
        Code.Mark(missing);
        EmitAwait();
        Code.Mark(done);
        Code.Emit(OpCode.LoadLocal, 1, mode);
        Code.Jump(OpCode.ResumeYield, -1, finished, -1);
        EmitReturnValue();
        Code.Mark(finished);
        _f.ReleaseRegister(mode);
        _f.ReleaseRegister(iterator);
    }

    // The delegate's first step is a next() without a value.
    private void EmitFirstResumption()
    {
        Code.Emit(OpCode.PushUndefined, 1);
        Code.Emit(OpCode.PushInt, 1, (int)ResumeMode.Next);
    }

    // Steps a loop's iterator: its value on the stack, or a jump once it has none.
    private void EmitIteratorNext(int iterator, bool isAwait, Emitter.Label exhausted)
    {
        if (!isAwait)
        {
            Code.Jump(OpCode.IteratorNext, 1, exhausted, 0, iterator);
            return;
        }
        Code.Emit(OpCode.AsyncIteratorNext, 1, iterator);
        EmitAwait();
        Code.Jump(OpCode.AsyncIteratorValue, 0, exhausted, -1, iterator);
    }

    // Closes an iterator left early; quietly as an exception leaves, which goes on whatever return() does.
    private void EmitIteratorClose(int iterator, bool isAwait, bool quietly)
    {
        if (!isAwait)
        {
            Code.Emit(quietly ? OpCode.IteratorCloseQuietly : OpCode.IteratorClose, 0, iterator);
            return;
        }
        var closed = new Emitter.Label();
        Code.Jump(OpCode.AsyncIteratorReturn, 1, closed, 0, iterator, quietly ? 1 : 0);
        if (quietly)
        {
            Code.Emit(OpCode.Await, 1);
            Code.Emit(OpCode.Pop, -1);
        }
        else
        {
            EmitAwait();
            Code.Emit(OpCode.CheckIteratorResult, 0);
        }
        Code.Emit(OpCode.Pop, -1);
        Code.Mark(closed);
    }
}
