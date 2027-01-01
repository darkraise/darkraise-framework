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
    Drop, // count: that many values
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
    StepLocal, // [register, key, step] adds 1 or -1 to a binding, in its dead zone too when key is not -1
    LoadEnv, // [hops, slot] → value
    StoreEnv, // [hops, slot] value →
    LoadEnvChecked, // [hops, slot, key] → value
    StoreEnvChecked, // [hops, slot, key] value →
    LoadImport, // [import, key] → value (another module's binding)
    LoadGlobal, // [key] → value
    TypeofGlobal, // [key] → type name
    StoreGlobal, // [key] value →
    StoreGlobalVar, // [key] value → (nothing is stored when a global let or const has the name)
    InitGlobalLexical, // [key] value →
    DeleteGlobal, // [key] → boolean
    LoadScopeThis, // [key] → the scope object a handler attribute's free name is found on, or undefined

    // The same of the names of an object, a `with` statement's or the variables of direct evals (`with`: 1 or 0), which is
    // undefined until there is one. Each jumps, with the object dropped, when the object has no such name.
    LoadName, // [next, key, with] object → value
    LoadNameMethod, // [next, key, with] object → function this
    StoreName, // [next, key, with] value object →
    DeleteName, // [next, key, with] object → boolean
    ToNames, // value → object (what a `with` statement looks names up in)
    DeclareVariable, // [hops, slot, key] value → (a variable of a direct eval; an Empty value leaves the one there is)
    DeclareGlobalFunction, // [key] value →
    ThrowConstAssign, // [key] → (throws)
    PushEnv, // [template] (a new environment of the template's slots)
    PopEnv,
    CopyEnv, // (a copy of the current environment, for a loop's next iteration)

    // The frame.
    LoadThis, // → this
    LoadNewTarget, // → new.target
    LoadCallee, // → the running function
    LoadGlobalObject, // → globalThis
    CheckThis, // this → this (throws while a derived constructor has not called super())
    BindThis, // object → object, now the frame's `this` (throws when it is bound already)
    BindThisEnv, // [hops, slot] object → object, the same for a `this` that arrow functions capture
    DerivedResult, // value this → what a derived constructor returns
    CreateArguments, // → arguments
    MapArgument, // [index, hops, slot] arguments → (its element is the parameter kept there)
    CreateRest, // [first] → array

    // Objects.
    NewObject, // [properties it probably gets] → object
    NewArray, // [count] elements… → array (an Empty element is a hole)
    ArrayAppend, // array value → array (Empty adds a hole)
    ArraySpread, // [text, use] array iterable → array
    DefineField, // [key] object value → object
    DefineComputed, // [named] object key value → object (named: the key names an anonymous function)
    DefineMember, // [flags, key] target… function → target… (a method or accessor; MemberFlags picks the target)
    DefineMemberComputed, // [flags] target… key function → target…
    DefineClass, // [function, extends] (superclass, when it extends one) → constructor prototype
    NameClass, // key constructor prototype → key constructor prototype (the class takes the key as its name)
    NewPrivateName, // [text, class name, kind] → name (PrivateKind)
    DefinePrivateMember, // [flags] target… name function → target… (a private method or accessor)
    DefinePrivate, // object name value → object (a private field)
    DefineClassField, // [named] object key value → object (throws when the object refuses it)
    GetPrivate, // object name → value
    SetPrivate, // object name value → value
    GetPrivateMethod, // object name → function object
    HasPrivate, // name object → boolean
    CopyProperties, // object source → object (the source's own enumerable properties)
    ObjectRest, // [count] source keys… → object (the source's properties but those keys)
    CheckObject, // [text, key] value → value (throws when null or undefined cannot be destructured)
    SetPrototypeField, // object value → object (`__proto__: value` in a literal)
    GetNamed, // [key] object → value
    GetElement, // object key → value
    SetNamed, // [key] object value → value
    SetElement, // object key value → value
    GetMethod, // [key] object → function object
    GetMethodElement, // object key → function object
    GetSuper, // this key → value
    SetSuper, // this key value → value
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
    ToNumeric, // ToNumber that leaves a BigInt
    Not,
    BitwiseNot,
    Typeof,
    Void,
    Increment,
    Decrement,
    ToText, // value → string
    TemplateConcat, // [count] strings… → string
    TemplateObject, // [site] → the array a tagged template at that place gives each time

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
    CallSpread, // [text] function this array → result
    CallEval, // [count, text, site] function this arguments… → result (a direct eval when it is the real one)
    New, // [count, text] constructor arguments… → object
    NewSpread, // [text] constructor array → object
    SuperConstructor, // function → its prototype, the class it extends
    SuperCall, // [count, class name] constructor newTarget arguments… → object
    SuperCallSpread, // [class name] constructor newTarget array → object
    Closure, // [function] → function
    MethodClosure, // [function, depth] → function (its home is the object that depth below the top)
    Return, // value →
    ReturnUndefined,

    // Exceptions and finally blocks.
    Throw, // value →
    ThrowReference, // [message] → (throws a ReferenceError)
    EnterTry, // [handler] (the handler gets the exception on the stack)
    LeaveTry,
    NewRegExp, // [source constant, flags constant] → a new RegExp

    ImportCall, // specifier, options → a promise of the module's namespace

    Await, // value → (the frame waits) value, rejected
    AwaitResume, // value, rejected → value, or throws it

    // Generators: a frame that yields is left, and resumed with a value and a ResumeMode.
    InitialYield, // (the frame waits; its caller gets the generator, or a module's gets undefined)
    Yield, // value → received, mode
    YieldDelegate, // value, raw → received, mode (raw: the value is the delegate's result object, handed on as it is)
    AsyncYield, // value → received, mode (the oldest request's promise gets the value)
    ResumeYield, // [target] received, mode → received; jumps for next, throws for throw, goes on for return
    JumpIfNotReturn, // [target] mode → mode
    AwaitedReturn, // value, rejected → value, mode (return, or throw when it was rejected)
    DelegateStep, // [done, register] received, mode → value, raw, or jumps when done with value, returned
    AsyncDelegateCall, // [missing, register, mode register] received, mode → result to await, or jumps with received
    AsyncDelegateResult, // [done, mode register] result → value, or jumps with the value when done

    Gosub, // [target] → return address
    Ret, // return address →

    // for-in.
    ForInStart, // object → iterator
    ForInNext, // [exit, register] → key, or jumps to exit when done

    // Iteration: the iterator is kept in a register.
    GetIterator, // [text, use] iterable → iterator
    IteratorNext, // [exit, register] → value, or jumps to exit when done
    IteratorStep, // [register] → value, or undefined when done
    IteratorRest, // [register] → array of the values left
    IteratorClose, // [register] (calls return() unless done)
    IteratorCloseQuietly, // [register] (the same, as an exception leaves: errors of return() are dropped)

    // The same of an async iterator, whose results are awaited in between.
    GetAsyncIterator, // [text] iterable → iterator
    AsyncIteratorNext, // [register] → result to await
    AsyncIteratorValue, // [exit, register] result → value, or jumps to exit when done
    AsyncIteratorReturn, // [skip, register, quietly] → result to await, or jumps when there is nothing to close
    CheckIteratorResult, // result → result (throws when it is no object)
}

/// <summary>What a private name names, for the messages about an object without it.</summary>
internal enum PrivateKind
{
    Field,
    Method,
    StaticMethod,
}

/// <summary>What a class's or an object literal's member is, for <see cref="OpCode.DefineMember"/>.</summary>
[Flags]
internal enum MemberFlags
{
    None = 0,
    Getter = 1,
    Setter = 2,

    // On the class itself, not on its prototype.
    Static = 4,

    // An object literal's members are enumerable, a class's are not.
    Enumerable = 8,
}
