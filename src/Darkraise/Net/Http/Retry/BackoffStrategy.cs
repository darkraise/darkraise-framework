namespace Darkraise.Net.Http.Retry;

public enum BackoffStrategy
{
    Fixed,
    Linear,
    Exponential,
}
