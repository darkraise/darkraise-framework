using System.Text.Json;
using RemoteCryptoSpike.Kem;

namespace RemoteCryptoSpike.Vectors;

/// <summary>
/// Every ML-KEM-768 case of NIST's ACVP files for FIPS 203 (<c>Vectors/acvp/SOURCE.md</c>), read from beside the
/// executable.
/// </summary>
internal static class MlKemVectors
{
    private const string ParameterSet = "ML-KEM-768";
    private const string KeyGeneration = "keyGen";
    private const string Encapsulation = "encapsulation";
    private const string Decapsulation = "decapsulation";
    private const string EncapsulationKeyCheck = "encapsulationKeyCheck";
    private const string DecapsulationKeyCheck = "decapsulationKeyCheck";

    public static void Register()
    {
        VectorRunner.Register("mlkem768-keygen", RunKeyGen);
        VectorRunner.Register("mlkem768-encap", RunEncap);
        VectorRunner.Register("mlkem768-decap", RunDecap);
    }

    private static void RunKeyGen(VectorGroup group)
    {
        byte[] ek = new byte[MlKem768.EncapsulationKeySize];
        byte[] dk = new byte[MlKem768.DecapsulationKeySize];
        using JsonDocument document = Load("keyGen.json");
        foreach (JsonElement test in Tests(document, KeyGeneration))
        {
            MlKem768.KeyGen(Hex(test, "d"), Hex(test, "z"), ek, dk);
            bool held = group.Equal(Hex(test, "ek"), ek) & group.Equal(Hex(test, "dk"), dk);
            group.End(Name(test), held);
        }
    }

    private static void RunEncap(VectorGroup group)
    {
        byte[] c = new byte[MlKem768.CiphertextSize];
        byte[] k = new byte[MlKem768.SharedSecretSize];
        using JsonDocument document = Load("encapDecap.json");
        foreach (JsonElement test in Tests(document, Encapsulation))
        {
            MlKem768.Encaps(Hex(test, "ek"), Hex(test, "m"), c, k);
            bool held = group.Equal(Hex(test, "c"), c) & group.Equal(Hex(test, "k"), k);
            group.End(Name(test), held);
        }

        // The key checks come after the cases above, so --corrupt has altered a byte string by now.
        foreach (JsonElement test in Tests(document, EncapsulationKeyCheck))
        {
            bool expected = test.GetProperty("testPassed").GetBoolean();
            group.End(Name(test), MlKem768.CheckEncapsulationKey(Hex(test, "ek")) == expected);
        }
    }

    private static void RunDecap(VectorGroup group)
    {
        byte[] k = new byte[MlKem768.SharedSecretSize];
        using JsonDocument document = Load("encapDecap.json");
        foreach (JsonElement test in Tests(document, Decapsulation))
        {
            MlKem768.Decaps(Hex(test, "dk"), Hex(test, "c"), k);
            group.End(Name(test), group.Equal(Hex(test, "k"), k));
        }

        foreach (JsonElement test in Tests(document, DecapsulationKeyCheck))
        {
            bool expected = test.GetProperty("testPassed").GetBoolean();
            group.End(Name(test), MlKem768.CheckDecapsulationKey(Hex(test, "dk")) == expected);
        }

        // A kind this file does not know is counted, not run.
        int other = 0;
        foreach (JsonElement testGroup in document.RootElement.GetProperty("testGroups").EnumerateArray())
        {
            string function = Function(testGroup);
            bool known = function is Encapsulation or Decapsulation or EncapsulationKeyCheck or DecapsulationKeyCheck;
            if (testGroup.GetProperty("parameterSet").GetString() == ParameterSet && !known)
            {
                other += testGroup.GetProperty("tests").GetArrayLength();
            }
        }

        if (other > 0)
        {
            Console.WriteLine($"mlkem768-other: {other} not run");
        }
    }

    private static JsonDocument Load(string file) =>
        JsonDocument.Parse(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Vectors", "acvp", file)));

    private static IEnumerable<JsonElement> Tests(JsonDocument document, string function)
    {
        foreach (JsonElement testGroup in document.RootElement.GetProperty("testGroups").EnumerateArray())
        {
            if (testGroup.GetProperty("parameterSet").GetString() != ParameterSet || Function(testGroup) != function)
            {
                continue;
            }

            foreach (JsonElement test in testGroup.GetProperty("tests").EnumerateArray())
            {
                yield return test;
            }
        }
    }

    // The key-generation file's groups carry no function field.
    private static string Function(JsonElement testGroup) =>
        testGroup.TryGetProperty("function", out JsonElement function) ? function.GetString()! : KeyGeneration;

    private static string Name(JsonElement test) => $"tc{test.GetProperty("tcId").GetInt32()}";

    private static byte[] Hex(JsonElement test, string property) =>
        Convert.FromHexString(test.GetProperty(property).GetString()!);
}
