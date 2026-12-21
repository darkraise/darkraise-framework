namespace Darkraise.Scripting.Compiling;

/// <summary>
/// The instructions of the stack machine. Each is an <see cref="int"/> followed by its operands; the comments give the
/// operands in brackets and the stack before and after, top on the right.
/// </summary>
internal enum OpCode
{
    Nop,

    // Constants: → value.
    PushUndefined,
    PushNull,
    PushTrue,
    PushFalse,
    PushEmpty,
    PushInt, // [value]
    PushConst, // [constant]

    // Stack shuffles.
    Pop, // a →
    Dup, // a → a a
    Dup2, // a b → a b a b
    Swap, // a b → b a
    Rot3, // a b c → c a b
    Rot4, // a b c d → d a b c

    // Bindings. A checked load or store throws in the binding's temporal dead zone; [key] names it.
    LoadLocal, // [register] → value
    StoreLocal, // [register] value →
    LoadLocalChecked, // [register, key] → value
    StoreLocalChecked, // [register, key] value →
    LoadEnv, // [hops, slot] → value
    StoreEnv, // [hops, slot] value →
    LoadEnvChecked, // [hops, slot, key] → value
    StoreEnvChecked, // [hops, slot, key] value →
    LoadGlobal, // [key] → value
    TypeofGlobal, // [key] → type name
    StoreGlobal, // [key] value →
    InitGlobalLexical, // [key] value →
    DeleteGlobal, // [key] → boolean
    ThrowConstAssign, // [key] → (throws)
    PushEnv, // [template] (a new environment of the template's slots)
    PopEnv,
    CopyEnv, // (a copy of the current environment, for a loop's next iteration)

    // The frame.
    LoadThis, // → this
    LoadNewTarget, // → new.target
    LoadCallee, // → the running function
    LoadGlobalObject, // → globalThis
    CreateArguments, // → arguments
    CreateRest, // [first] → array

    // Objects.
    NewObject, // → object
    NewArray, // [count] elements… → array (an Empty element is a hole)
    DefineField, // [key] object value → object
    DefineComputed, // object key value → object
    SetPrototypeField, // object value → object (`__proto__: value` in a literal)
    GetNamed, // [key] object → value
    GetElement, // object key → value
    SetNamed, // [key] object value → value
    SetElement, // object key value → value
    GetMethod, // [key] object → function object
    GetMethodElement, // object key → function object
    DeleteNamed, // [key] object → boolean
    DeleteElement, // object key → boolean
    ToPropertyKey, // value → key

    // Operators.
    Add,
    Subtract,
    Multiply,
    Divide,
    Remainder,
    Exponent,
    ShiftLeft,
    ShiftRight,
    UnsignedShiftRight,
    BitwiseAnd,
    BitwiseOr,
    BitwiseXor,
    Equal,
    NotEqual,
    StrictEqual,
    StrictNotEqual,
    Less,
    Greater,
    LessEqual,
    GreaterEqual,
    In,
    Instanceof,
    Negate,
    ToNumber,
    Not,
    BitwiseNot,
    Typeof,
    Void,
    Increment,
    Decrement,
    TemplateConcat, // [count] values… → string

    // Control.
    Jump, // [target]
    JumpIfFalse, // [target] value →
    JumpIfTrue, // [target] value →
    JumpIfFalseKeep, // [target] value → value when it jumps, → when not
    JumpIfTrueKeep, // [target]
    JumpIfNotNullishKeep, // [target]
    JumpIfNotUndefined, // [target] value →
    OptionalJump, // [target, depth, pop] jumps, dropping pop values, when the value depth below the top is nullish
    Call, // [count, text] function this arguments… → result
    New, // [count, text] constructor arguments… → object
    Closure, // [function] → function
    Return, // value →
    ReturnUndefined,

    // Exceptions and finally blocks.
    Throw, // value →
    EnterTry, // [handler] (the handler gets the exception on the stack)
    LeaveTry,
    Gosub, // [target] → return address
    Ret, // return address →

    // for-in.
    ForInStart, // object → iterator
    ForInNext, // [register, exit] → key, or jumps to exit when done
}
