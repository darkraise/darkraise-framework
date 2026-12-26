"""Breaks the security rules of the Legacy profile one at a time and demands that the tests of planted.md go red (D3 of the plan).

    python docs/dforge/work/2026-12-26-0547-remote-legacy/evidence/planted.py                 every fault
    python docs/dforge/work/2026-12-26-0547-remote-legacy/evidence/planted.py --phase 4       those that planted.md gives phase 4
    python docs/dforge/work/2026-12-26-0547-remote-legacy/evidence/planted.py F1 F15          these

This file holds the faults of this part alone. The machinery is part 8's planted.py: it plants all faults in one build, each behind
`Planted.On("F1")`, runs the named tests with none switched on (all green, none skipped) and then once for each fault, and puts the
sources back however it ends. An entry:

    Fault("F12", "<file below src/Darkraise/Remote>", \"\"\"<text that stands there once>\"\"\", \"\"\"<its replacement>\"\"\", ["Class.Method", ...]),

It refuses to start when a file it changes differs from HEAD, so it runs after a commit, and nobody edits meanwhile.
Exit: 0 when every fault was found, 1 when one was not or the build failed, 2 for bad arguments or a tree that is not clean.
"""

import importlib.util
import pathlib
import sys

HERE = pathlib.Path(__file__).resolve().parent
PART_8 = HERE.parents[1] / "2026-12-25-2315-remote-certificates/evidence"


def load(name):
    """A script of part 8 as a module. Nothing is written beside it."""
    sys.dont_write_bytecode = True
    spec = importlib.util.spec_from_file_location(f"part_8_{name}", PART_8 / f"{name}.py")
    module = importlib.util.module_from_spec(spec)
    sys.modules[spec.name] = module  # its dataclass looks itself up there
    spec.loader.exec_module(module)
    return module


machinery = load("planted")
Fault = machinery.Fault

FAULTS = [
    Fault(
        "F1",
        "Cryptography/DiffieHellmanGroup.cs",
        """        if (IsInRange(key))
""",
        """        if (Planted.On("F1") || IsInRange(key))
""",
        [
            "DiffieHellmanGroupTests.A_peer_key_outside_the_range_is_refused_in_the_group_of_a_server_too",
            "DiffieHellmanExchangeTests.A_server_value_that_is_no_number_of_the_group_ends_the_exchange",
        ],
    ),
    Fault(
        "F2",
        "Cryptography/DiffieHellmanGroup.cs",
        """            if (!IsKnownInAdvance(sharedSecret))""",
        """            if (Planted.On("F2") || !IsKnownInAdvance(sharedSecret))""",
        [
            "DiffieHellmanGroupTests.A_secret_that_was_known_in_advance_is_refused_and_cleared",
            "GroupExchangeTests.A_server_value_that_gives_the_secret_away_ends_the_exchange",
        ],
    ),
    Fault(
        "F3",
        "Cryptography/DiffieHellmanGroup.cs",
        """        if (bits < MinModulusBits ||""",
        """        if (bits < (Planted.On("F3") ? 1024 : MinModulusBits) ||""",
        [
            "DiffieHellmanGroupTests.A_modulus_from_a_server_is_odd_and_has_2048_to_8192_bits",
            "GroupExchangeTests.A_group_is_taken_within_its_bounds",
            "LegacyConnectionTests.A_group_that_is_not_taken_ends_the_connect_before_anything_is_sent_for_it",
        ],
    ),
    Fault(
        "F4",
        "Cryptography/DiffieHellmanGroup.cs",
        """        if (!named.IsInRange(g))""",
        """        if (!Planted.On("F4") && !named.IsInRange(g))""",
        [
            "DiffieHellmanGroupTests.A_generator_from_a_server_is_above_1_and_below_the_modulus_less_1",
            "LegacyConnectionTests.A_group_that_is_not_taken_ends_the_connect_before_anything_is_sent_for_it",
        ],
    ),
    Fault(
        "F5",
        "Cryptography/DiffieHellmanGroup.cs",
        """privateKeySize: p.Length);""",
        """privateKeySize: Planted.On("F5") ? 32 : p.Length);""",
        [
            "GroupExchangeTests.A_group_is_taken_within_its_bounds",
            "DiffieHellmanGroupTests.A_private_key_for_the_group_of_a_server_is_random_in_its_whole_length",
        ],
    ),
    Fault(
        "F6",
        "Ssh/Transport/GroupExchange.cs",
        """        WriteSizes(Fields);""",
        """        if (!Planted.On("F6")) WriteSizes(Fields);""",
        [
            "GroupExchangeTests.Both_sides_reach_one_secret_one_hash_and_the_same_keys",
            "SshServerPeerTests.Each_key_exchange_works_twice",
        ],
    ),
    Fault(
        "F7",
        "Ssh/Transport/DiffieHellmanExchangeKey.cs",
        """        CryptographicOperations.ZeroMemory(_privateKey);""",
        """        if (!Planted.On("F7")) CryptographicOperations.ZeroMemory(_privateKey);""",
        [
            "DiffieHellmanExchangeTests.Dispose_clears_the_exponent_and_the_secret_and_ends_the_use",
            "GroupExchangeTests.Dispose_clears_the_exponent_and_the_secret_and_ends_the_use",
        ],
    ),
    Fault(
        "F8",
        "Ssh/Transport/CtrEncryptAndMacPacketCipher.cs",
        """        bool isAuthentic = Crypto""",
        """        bool isAuthentic = Planted.On("F8") || Crypto""",
        [
            "CtrEncryptAndMacPacketCipherTests.A_flipped_bit_is_refused_with_one_code",
            "LegacyConnectionTests.A_length_that_was_changed_to_one_that_can_be_ends_like_a_wrong_MAC_once_so_many_bytes_have_come",
        ],
    ),
    Fault(
        "F9",
        "Ssh/Transport/CtrEncryptAndMacPacketCipher.cs",
        """        if (!isAuthentic)""",
        """        if (!isAuthentic && !Planted.On("F9"))""",
        [
            "CtrEncryptAndMacPacketCipherTests.A_refused_packet_is_wiped",
        ],
    ),
    Fault(
        "F10",
        "Ssh/Transport/CtrEncryptAndMacPacketCipher.cs",
        """        _mac.AppendData(number);""",
        """        if (!Planted.On("F10")) _mac.AppendData(number);""",
        [
            "CtrEncryptAndMacPacketCipherTests.A_packet_is_the_one_that_OpenSSH_accepted",
            "CtrEncryptAndMacPacketCipherTests.A_run_of_packets_is_the_one_of_the_reference",
        ],
    ),
    Fault(
        "F11",
        "Ssh/Transport/PacketOpener.cs",
        """        size = PacketCipher.LengthFieldSize + _packetLength + _cipher.TagSize;
        if (buffer.Length < size)
        {
""",
        """        size = PacketCipher.LengthFieldSize + _packetLength + _cipher.TagSize;
        if (buffer.Length < size)
        {
            if (Planted.On("F11")) _packetLength = 0;
""",
        [
            "CtrEncryptAndMacPacketCipherTests.A_stream_cut_anywhere_opens_to_the_same_packets",
            "PacketOpenerTests.A_header_that_is_decrypted_in_place_is_read_once",
            "LegacyConnectionTests.Reads_of_a_single_byte_make_the_same_connection_with_an_open_first_block",
        ],
    ),
    Fault(
        "F12",
        "Ssh/Transport/PacketOpener.cs",
        """    private int LengthError => _cipher""",
        """    private int LengthError => !Planted.On("F12") && _cipher""",
        [
            "CtrEncryptAndMacPacketCipherTests.A_flipped_bit_is_refused_with_one_code",
            "PacketOpenerTests.A_length_out_of_a_decrypted_block_is_refused_like_a_tag",
        ],
    ),
    Fault(
        "F13",
        "Ssh/Transport/KeyDerivation.cs",
        """        SshMacAlgorithm? mac = toServer ?""",
        """        SshMacAlgorithm? mac = toServer || Planted.On("F13") ?""",
        [
            "LegacyConnectionTests.The_two_directions_may_differ_in_everything",
            "LegacyConnectionTests.New_keys_keep_two_directions_that_differ",
        ],
    ),
    Fault(
        "F15",
        "Ssh/Transport/SshAlgorithms.cs",
        """    public static SshAlgorithms Modern { get; } = new();""",
        """    public static SshAlgorithms Modern { get; } =
        Planted.On("F15") ? new() { Macs = [.. ModernMacs, SshMacAlgorithm.HmacSha256] } : new();""",
        [
            "LegacyPolicyTests.What_modern_sends_is_not_changed_by_a_byte",
            "LegacyConnectionTests.What_the_default_policy_offers_is_what_it_was",
        ],
    ),
    Fault(
        "F20",
        "Ssh/Transport/KexNegotiation.cs",
        """        Reaches(SshAlgorithms.Legacy, server) && !Reaches(SshAlgorithms.Modern, server);""",
        """        Reaches(SshAlgorithms.Legacy, server) && (Planted.On("F20") || !Reaches(SshAlgorithms.Modern, server));""",
        ["LegacyPolicyTests.A_policy_that_is_narrower_than_modern_is_not_sent_to_legacy"],
    ),
]

if __name__ == "__main__":
    machinery.FAULTS, machinery.HERE, machinery.__doc__ = FAULTS, HERE, __doc__
    if not FAULTS:
        machinery.stop("there is no entry yet")
    sys.exit(machinery.main())
