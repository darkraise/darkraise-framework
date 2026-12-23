using Darkraise.Remote.Ssh.Keys;

namespace Darkraise.Tests.Remote.Ssh.KnownHosts;

// Host keys as a line of known_hosts has them. Nothing here signs, so the keys are plain numbers: 32 equal bytes for each of the
// Ed25519 ones, the base point of the curve for the ECDSA one.
internal static class KnownHostsKeys
{
    public const string Old = "ssh-ed25519 AAAAC3NzaC1lZDI1NTE5AAAAIAEBAQEBAQEBAQEBAQEBAQEBAQEBAQEBAQEBAQEBAQEB";
    public const string New = "ssh-ed25519 AAAAC3NzaC1lZDI1NTE5AAAAIAICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgIC";
    public const string Third = "ssh-ed25519 AAAAC3NzaC1lZDI1NTE5AAAAIAMDAwMDAwMDAwMDAwMDAwMDAwMDAwMDAwMDAwMDAwMD";

    public const string Ecdsa =
        "ecdsa-sha2-nistp256 AAAAE2VjZHNhLXNoYTItbmlzdHAyNTYAAAAIbmlzdHAyNTYAAABBBGsX0fLhLEJH+Lzm5WOkQPJ3A32BLeszoPShOUXYmMKWT+NC4v4af5uO5+tKfA+eFivOM1drMV7Oy7ZAaDe/UfU=";

    public const string Rsa =
        "ssh-rsa AAAAB3NzaC1yc2EAAAADAQABAAAAgQDBAAECAwQFBgcICQoLDA0ODxAREhMUFRYXGBkaGxwdHh8gISIjJCUmJygpKissLS4vMDEyMzQ1Njc4OTo7PD0+P0BBQkNERUZHSElKS0xNTk9QUVJTVFVWV1hZWltcXV5fYGFiY2RlZmdoaWprbG1ub3BxcnN0dXZ3eHl6e3x9AQ==";

    // Of a type the module does not know.
    public const string Dss = "ssh-dss AAAAB3NzaC1kc3MAAAABAQAAAAEC";

    public const string NewFingerprint = "SHA256:baqJQcVDEweKmw1OiZxGooCG2MGxYtwsQQzzOstxmiA";

    // host.example.org, and the same with port 2222, under the salt 0, 1, 2 to 19: HMAC-SHA1 as Python's hmac module has it.
    public const string HashedHost = "|1|AAECAwQFBgcICQoLDA0ODxAREhM=|ruxWbvXAOX2yXIbyTaK8JZ50uWk=";
    public const string HashedHostOn2222 = "|1|AAECAwQFBgcICQoLDA0ODxAREhM=|TV2cxuDNdsVLR2SjZt3tJvhMIdM=";

    public static SshPublicKey Key(string text) => SshPublicKey.Parse(text);
}
