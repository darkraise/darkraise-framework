using System;
using System.Linq;

namespace Darkraise.Extensions.Helpers;

public static class StringHelper
{
    const string chars = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789";
    const string numbers = "0123456789";

    private static readonly Random _random = new();

    //public static string RandomString(int length)
    //    => new string(Enumerable
    //            .Repeat(chars, length)
    //            .Select(s => s[_random.Next(s.Length)])
    //            .ToArray());

    public static string RandomString(int length)
    {
        return new(Enumerable.Range(1, length).Select(x => chars[_random.Next(chars.Length)]).ToArray());
    }

    public static string RandomNumberString(int length)
    {
        return new(Enumerable.Range(1, length).Select(x => numbers[_random.Next(numbers.Length)]).ToArray());
    }

    //public static string RandomSentence(int wordsCount)
    //{
    //    Func<int, int> getWordLength = (int maxLength) =>
    //    {
    //        return _random.Next(2, maxLength);
    //    };


    //}
}
