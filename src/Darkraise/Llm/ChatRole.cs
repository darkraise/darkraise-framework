namespace Darkraise.Llm;

/// <summary>Who a message is from.</summary>
public enum ChatRole
{
    /// <summary>The user.</summary>
    User,

    /// <summary>The model.</summary>
    Assistant,

    /// <summary>The program, with the results of the tools the model called.</summary>
    Tool,
}
