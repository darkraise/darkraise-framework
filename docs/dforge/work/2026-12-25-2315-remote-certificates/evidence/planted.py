"""Breaks the security rules one at a time and demands that the tests of planted.md go red (D3 of the plan).

    python docs/dforge/work/2026-12-25-2315-remote-certificates/evidence/planted.py                 every fault
    python docs/dforge/work/2026-12-25-2315-remote-certificates/evidence/planted.py --phase 4       those that planted.md gives phase 4
    python docs/dforge/work/2026-12-25-2315-remote-certificates/evidence/planted.py F1 F15          these

All faults that are taken stand in one build, each behind `Planted.On("F1")`, which an environment variable switches on. With none
switched on, every named test has to pass and none may skip; then with each fault, each of its tests has to fail in at least one row.
A clause that needs several places has an entry for each, with the same id and the same tests.
It refuses to start when a file it changes differs from HEAD, and puts the files back however it ends; when it was killed, the next
start does that first. Nobody edits meanwhile. The builds and the runs go through tools/dq/dq.
Exit: 0 when every fault was found, 1 when one was not or the build failed, 2 for bad arguments or a tree that is not clean.
"""

import concurrent.futures
import dataclasses
import json
import os
import pathlib
import re
import signal
import subprocess
import sys
import time

HERE = pathlib.Path(__file__).resolve().parent
ROOT = HERE.parents[4]
MODULE = "src/Darkraise/Remote/"
SWITCH = MODULE + "Planted.cs"
OUT = ROOT / "artifacts/planted"
KEPT = OUT / "kept.json"
HOST = ROOT / "tests/Darkraise.Remote.Dev/bin/Release/net10.0/darkraise-core-tests.dll"
AT_A_TIME = 3
SWITCH_TEXT = """namespace Darkraise.Remote;

internal static class Planted
{
    private static readonly string? Fault = Environment.GetEnvironmentVariable("DARKRAISE_PLANTED");

    internal static bool On(string fault) => Fault == fault;
}
"""


@dataclasses.dataclass
class Fault:
    id: str
    file: str  # below src/Darkraise/Remote
    text: str  # stands there once
    replacement: str
    tests: list


FAULTS = [
    Fault(
        "F1",
        "Ssh/Keys/SshCertificate.cs",
        """            reader.ExpectEnd();
            return new SshCertificate(blob.ToArray(), signedLength, key, authority)""",
        """            if (!Planted.On("F1")) reader.ExpectEnd();
            return new SshCertificate(blob[..^reader.Remaining].ToArray(), signedLength, key, authority)""",
        ["SshCertificateTests.What_is_no_certificate_or_not_signed_by_its_authority_is_refused"],
    ),
    Fault(
        "F2",
        "Ssh/Keys/SshCertificate.cs",
        """            RequireRoom(principals, "principals", limits);""",
        """            if (!Planted.On("F2")) RequireRoom(principals, "principals", limits);""",
        [
            "SshCertificateTests.As_many_entries_as_the_limit_are_within_it_and_one_more_is_not",
            "SshCertificateTests.Reading_one_unverified_keeps_to_the_limit_of_entries_too",
        ],
    ),
    Fault(
        "F3",
        "Ssh/Keys/SshCertificate.cs",
        """                && Authority.Verify(algorithm, _blob.AsSpan(0, _signedLength), signature)""",
        """                && (Planted.On("F3") || Authority.Verify(algorithm, _blob.AsSpan(0, _signedLength), signature))""",
        [
            "SshCertificateTests.What_is_no_certificate_or_not_signed_by_its_authority_is_refused",
            "SshCertificateTests.No_certificate_with_a_changed_bit_is_a_verified_one",
        ],
    ),
    Fault(
        "F4",
        "Ssh/Keys/SshCertificate.cs",
        """IsMadeWithWhatIsNotChecked(signature))
        {
            return null;""",
        """IsMadeWithWhatIsNotChecked(signature))
        {
            return Planted.On("F4") ? SshSignatureAlgorithm.Ed25519 : null;""",
        [
            "SshCertificateTests.A_signature_that_cannot_be_checked_here_leaves_the_certificate_unverified",
        ],
    ),
    Fault(
        "F5",
        "Ssh/Keys/HostKeyContext.cs",
        """        return !authorities.Contains(""",
        """        return !Planted.On("F5") && !authorities.Contains(""",
        [
            "CertificateCheckTests.The_first_problem_there_is_is_named",
        ],
    ),
    Fault(
        "F6",
        "Ssh/Keys/HostKeyContext.cs",
        """: certificate.CriticalOptions.Count > 0""",
        """: !Planted.On("F6") && certificate.CriticalOptions.Count > 0""",
        [
            "CertificateCheckTests.The_first_problem_there_is_is_named",
        ],
    ),
    Fault(
        "F7",
        "Ssh/Keys/HostKeyContext.cs",
        """: now >= certificate.ValidBefore""",
        """: now >= certificate.ValidBefore && !(Planted.On("F7") && now == certificate.ValidBefore)""",
        [
            "CertificateCheckTests.A_certificate_is_valid_from_its_first_moment_until_its_last_but_not_at_it",
        ],
    ),
    Fault(
        "F8",
        "Ssh/Keys/HostKeyContext.cs",
        """        string host = CanonicalHost();""",
        """        if (Planted.On("F8") && certificate.Principals.Count == 0) return true;
        string host = CanonicalHost();""",
        [
            "CertificateCheckTests.A_principal_is_one_pattern_for_the_name_or_the_address_of_the_host",
        ],
    ),
    Fault(
        "F9",
        "Ssh/Keys/HostKeyContext.cs",
        """        && AuthoritySignatures.Contains(algorithm)""",
        """        && (Planted.On("F9") || AuthoritySignatures.Contains(algorithm))""",
        [
            "CertificateCheckTests.The_authority_signs_with_an_algorithm_of_the_connection",
        ],
    ),
    Fault(
        "F10",
        "Ssh/Keys/HostKeyContext.cs",
        """            || certificate.Authority.KeySize >= MinimumRsaKeySize""",
        """            || Planted.On("F10")
            || certificate.Authority.KeySize >= MinimumRsaKeySize""",
        [
            "CertificateCheckTests.An_RSA_authority_needs_as_long_a_key_as_any_other_RSA_key_of_the_connection",
        ],
    ),
    Fault(
        "F11",
        "Ssh/Keys/SshPublicKeySecurityKey.cs",
        """        _applicationHash.CopyTo(signed);""",
        """        (Planted.On("F11") ? new byte[SHA256.HashSizeInBytes] : _applicationHash).CopyTo(signed);""",
        [
            "SecurityKeySignatureTests.A_signature_holds_for_its_application_data_and_key_alone",
        ],
    ),
    Fault(
        "F12",
        "Ssh/Keys/Parsers/OpenSshKeyFile.cs",
        """            // The private section holds a handle, with which only the device can sign.""",
        """            if (Planted.On("F12") && passphrase is null && CipherOf(envelope).Encrypts) throw KeyFileErrors.PassphraseRequired();
            // The private section holds a handle, with which only the device can sign.""",
        [
            "OpenSshKeyFileTests.The_file_of_a_security_key_sends_its_user_to_the_agent",
        ],
    ),
    Fault(
        "F13",
        "Ssh/Keys/SshPrivateKey.cs",
        """                : certificate.Key != PublicKey""",
        """                : !Planted.On("F13") && certificate.Key != PublicKey""",
        [
            "CertificateFileTests.A_certificate_that_does_not_count_is_left_out_with_the_reason",
        ],
    ),
    Fault(
        "F14",
        "Ssh/Keys/Parsers/PuttyKeyFileArgon2.cs",
        """        if (memory > limits.MaxKeyDerivationMemory)""",
        """        if (!Planted.On("F14") && memory > limits.MaxKeyDerivationMemory)""",
        [
            "PuttyKeyFileTests.What_a_file_asks_of_Argon2_is_held_against_the_limits_before_it_is_done",
        ],
    ),
    Fault(
        "F15",
        "Ssh/Keys/Parsers/PuttyKeyFile.cs",
        """        PuttyKeyFileCipher.HasMac(""",
        """        Planted.On("F15") || PuttyKeyFileCipher.HasMac(""",
        ["PuttyKeyFileTests.A_changed_byte_in_any_field_is_found_by_the_MAC"],
    ),
    Fault(
        "F16",
        "Ssh/Keys/Parsers/PuttyKeyFileCipher.cs",
        """        AppendString(mac, comment);""",
        """        if (!Planted.On("F16")) AppendString(mac, comment);""",
        [
            "PuttyKeyFileTests.A_changed_byte_in_any_field_is_found_by_the_MAC",
        ],
    ),
    Fault(
        "F17",
        "Ssh/Keys/Parsers/PuttyKeyFile.cs",
        """        using SecretBuffer privatePart = PuttyKeyFileCipher.Decrypt(keys, stored.Span);""",
        """        SecretBuffer privatePart = PuttyKeyFileCipher.Decrypt(keys, stored.Span);
        using IDisposable? cleared = Planted.On("F17") ? null : privatePart;""",
        [
            "PuttyKeyFileTests.Nothing_of_a_key_is_left_in_memory",
        ],
    ),
    Fault(
        "F18",
        "Ssh/Keys/Parsers/PuttyKeyFile.cs",
        """            if (key.PublicKey.Equals(publicKey))""",
        """            if (Planted.On("F18") || key.PublicKey.Equals(publicKey))""",
        [
            "PuttyKeyFileTests.A_private_part_that_is_not_that_of_the_public_half_is_malformed",
        ],
    ),
    Fault(
        "F19",
        "Ssh/Keys/RsaExponents.cs",
        """&& LeavesOne(q, inverseQ, p, 0);""",
        """&& (Planted.On("F19") || LeavesOne(q, inverseQ, p, 0));""",
        [
            "PuttyKeyFileTests.An_RSA_key_in_which_only_the_inverse_of_a_prime_is_wrong_is_malformed",
        ],
    ),
    Fault(
        "F20",
        "Ssh/KnownHosts/KnownHostsFileFinding.cs",
        """_authorities.Keys.Where(key => !_revoked.ContainsKey(key))""",
        """_authorities.Keys.Where(key => Planted.On("F20") || !_revoked.ContainsKey(key))""",
        [
            "KnownHostsCertificateTests.A_revoked_key_and_a_revoked_authority_are_refused_without_a_question",
            "KnownHostsCertificateTests.Where_only_certificates_are_taken_nobody_is_asked_about_the_key",
        ],
    ),
    Fault(
        "F20",
        "Ssh/KnownHosts/KnownHostsText.cs",
        """        return context.Certificate is { } certificate && finding""",
        """        return !Planted.On("F20") && context.Certificate is { } certificate && finding""",
        [
            "KnownHostsCertificateTests.A_revoked_key_and_a_revoked_authority_are_refused_without_a_question",
            "KnownHostsCertificateTests.Where_only_certificates_are_taken_nobody_is_asked_about_the_key",
        ],
    ),
    Fault(
        "F21",
        "Ssh/KnownHosts/KnownHostsFileFinding.cs",
        """        if (!SshCertificate.KeyTypes.Contains(key.KeyType))""",
        """        if (Planted.On("F21") || !SshCertificate.KeyTypes.Contains(key.KeyType))""",
        [
            "KnownHostsCertificateTests.A_revoked_certificate_revokes_its_key_for_the_file_too",
        ],
    ),
    Fault(
        "F22",
        "Ssh/KnownHosts/KnownHostsFileFinding.cs",
        """                _keys.Add(key);""",
        """                _keys.Add(key);
                if (Planted.On("F22"))
                {
                    CoveredAt ??= TextOf(file.Path, lines.Number);
                    _authorities.TryAdd(key, (file.Path, lines.Number));
                }""",
        [
            "KnownHostsCertificateTests.A_line_without_a_marker_names_no_authority",
        ],
    ),
    Fault(
        "F23",
        "Ssh/KnownHosts/KnownHostsVerifier.cs",
        """{ CertificateProblem = judgement.Problem };""",
        """{ CertificateProblem = Planted.On("F23") ? null : judgement.Problem };""",
        [
            "KnownHostsCertificateTests.A_certificate_that_does_not_count_leaves_the_key_and_the_prompt_is_told_why",
        ],
    ),
    Fault(
        "F24",
        "Ssh/KnownHosts/KnownHostsJudgement.cs",
        """        else if (!context.AllowsBareKey)""",
        """        else if (!Planted.On("F24") && !context.AllowsBareKey)""",
        [
            "KnownHostsCertificateTests.Where_only_certificates_are_taken_nobody_is_asked_about_the_key",
        ],
    ),
    Fault(
        "F25",
        "Ssh/KnownHosts/KnownHostsVerifier.cs",
        """            if (_prompt is null)
            {""",
        """            if (_prompt is null)
            {
                if (Planted.On("F25") && judgement.Problem is not null) return HostKeyDecision.Accept;""",
        [
            "KnownHostsCertificateTests.Without_a_prompt_a_certificate_that_does_not_count_ends_in_a_refusal_that_says_why",
        ],
    ),
    Fault(
        "F26",
        "Ssh/Transport/KexLists.cs",
        """                knownKeyTypes.Contains(SshSignatureAlgorithms.CertificateTypeOf(""",
        """                !Planted.On("F26") && knownKeyTypes.Contains(SshSignatureAlgorithms.CertificateTypeOf(""",
        [
            "KexListsTests.A_certificate_that_was_asked_for_leads_and_the_others_stand_behind_the_keys",
        ],
    ),
    Fault(
        "F27",
        "Ssh/Transport/SshTransportExchange.cs",
        """Agreement.HostKey, _hash, _method.Signature.Span)""",
        """Planted.On("F27")
                ? key.SignatureAlgorithms.FirstOrDefault(one => key.Verify(one, _hash, _method.Signature.Span), Agreement.HostKey)
                : Agreement.HostKey, _hash, _method.Signature.Span)""",
        [
            "SshTransportCertificateTests.The_host_proves_itself_with_the_algorithm_that_was_agreed_on",
            "SshTransportCertificateTests.A_proof_by_another_algorithm_than_was_agreed_on_is_none",
        ],
    ),
    Fault(
        "F28",
        "Ssh/Transport/SshTransportExchange.cs",
        """        return key.Verify(""",
        """        return Planted.On("F28") || key.Verify(""",
        [
            "SshTransportCertificateTests.What_is_no_certificate_or_not_the_hosts_ends_the_connect_before_anybody_is_asked",
        ],
    ),
    Fault(
        "F29",
        "Ssh/Transport/SshTransportHandshake.cs",
        """flaw = decision == HostKeyDecision.AcceptCertificate ?""",
        """flaw = !Planted.On("F29") && decision == HostKeyDecision.AcceptCertificate ?""",
        [
            "SshTransportCertificateTests.A_certificate_that_the_verifier_trusts_has_to_hold",
        ],
    ),
    Fault(
        "F30",
        "Ssh/Transport/SshTransportHandshake.cs",
        """            HostKeyDecision.Accept when context.AllowsBareKey => null,""",
        """            HostKeyDecision.Accept when Planted.On("F30") || context.AllowsBareKey => null,""",
        [
            "SshTransportCertificateTests.What_the_answer_about_a_certificate_means_depends_on_whether_the_key_is_taken_alone",
        ],
    ),
    Fault(
        "F31",
        "Ssh/Transport/SshTransportHandshake.cs",
        """context.CheckCertificate([certificate.Authority], transport.Time.GetUtcNow());""",
        """context.CheckCertificate(
            [certificate.Authority],
            (Planted.On("F31") ? TimeProvider.System : transport.Time).GetUtcNow()
        );""",
        [
            "SshTransportCertificateTests.What_the_verifier_trusts_is_held_to_the_clock_and_the_policy_of_the_connection",
        ],
    ),
    Fault(
        "F32",
        "Ssh/Transport/SshTransportReceiver.cs",
        """            if (!shown.Span.SequenceEqual(accepted.Shown.Span))""",
        """            if (Planted.On("F32") ? key != accepted.Key : !shown.Span.SequenceEqual(accepted.Shown.Span))""",
        [
            "SshTransportCertificateTests.Anything_else_than_what_was_accepted_ends_the_connection_at_new_keys",
        ],
    ),
    Fault(
        "F33",
        "Ssh/Authentication/SshAuthenticatorKeys.cs",
        """if (!offer.Blob.Span.SequenceEqual(blob))""",
        """if (!Planted.On("F33") && !offer.Blob.Span.SequenceEqual(blob))""",
        [
            "SshAuthenticatorCertificateTests.An_ok_has_to_show_the_certificate_that_was_offered",
        ],
    ),
    Fault(
        "F34",
        "Ssh/Authentication/SshAuthenticatorKeys.cs",
        """offer.Key.KeySize < policy.MinimumRsaKeySize""",
        """offer.Key.KeySize < policy.MinimumRsaKeySize && !(Planted.On("F34") && offer.Certificate is not null)""",
        [
            "SshAuthenticatorCertificateTests.A_certificate_over_a_small_RSA_key_is_not_offered",
        ],
    ),
    Fault(
        "F35",
        "Ssh/Authentication/SshAuthenticatorWalk.cs",
        """_acceptedKeys.Contains(offer.Key) || """,
        """(_acceptedKeys.Contains(offer.Key)
            && !(
                Planted.On("F35")
                && offer.Certificate is { } shown
                && !_attempts.Exists(one =>
                    one.CertificateId == shown.KeyId && one.Outcome == SshAuthenticationOutcome.PartiallyAccepted
                )
            )) || """,
        [
            "SshAuthenticatorCertificateTests.After_a_partial_success_neither_the_key_nor_a_certificate_over_it_is_offered_again",
            "SshAuthenticatorCertificateFileTests.A_file_with_a_key_that_was_accepted_already_is_left_alone",
            "SshAuthenticatorAgentCertificateTests.A_key_that_was_accepted_from_the_agent_is_not_offered_from_its_file",
        ],
    ),
    Fault(
        "F36",
        "Ssh/Authentication/SshAuthenticatorKeyFiles.cs",
        """if (offered is null || IsSecurityKey(offered))""",
        """if (Planted.On("F36") || offered is null || IsSecurityKey(offered))""",
        [
            "SshAuthenticatorCertificateFileTests.Nobody_is_asked_for_a_passphrase_when_the_server_refuses_the_certificate_and_the_key",
        ],
    ),
    Fault(
        "F37",
        "Ssh/Authentication/SshAuthenticatorKeys.cs",
        """if (request.Length > SshAuthenticator""",
        """if (!Planted.On("F37") && request.Length > SshAuthenticator""",
        [
            "SshAuthenticatorCertificateTests.The_host_that_a_request_names_counts_for_its_length",
            "SshAuthenticatorCertificateFileTests.A_certificate_beside_a_file_that_is_too_long_leaves_the_key_its_turn",
        ],
    ),
    Fault(
        "F38",
        "Ssh/Agent/SshAgentMessages.cs",
        """(algorithm == SshSignatureAlgorithm.SecurityKeyEcdsaNistP256 && """,
        """((Planted.On("F38") || algorithm == SshSignatureAlgorithm.SecurityKeyEcdsaNistP256) && """,
        [
            "SshAgentCertificateTests.A_browsers_signature_is_taken_for_that_of_an_ECDSA_security_key_alone",
        ],
    ),
    Fault(
        "F39",
        "Ssh/Agent/SshAgentBinding.cs",
        """answer is [Success, ..] or""",
        """Planted.On("F39") || answer is [Success, ..] or""",
        [
            "SshAgentBindingTests.Only_the_word_for_success_is_a_binding",
        ],
    ),
    Fault(
        "F40",
        "Ssh/Transport/SshTransportReceiver.cs",
        """_transport.HostKeyBlob = exchange.HostKeyBlob;""",
        """_transport.HostKeyBlob = Planted.On("F40") ? key.Blob : exchange.HostKeyBlob;""",
        [
            "SshConnectionCertificateTests.The_login_names_the_host_that_was_proved",
        ],
    ),
    Fault(
        "F41",
        "Ssh/Authentication/SshAuthenticatorKeys.cs",
        """SshAuthenticationOutcome? outcome = await QueryAsync(offer).ConfigureAwait(false);""",
        """SshAuthenticationOutcome? outcome = Planted.On("F41") ? null : await QueryAsync(offer).ConfigureAwait(false);""",
        [
            "SshAuthenticatorSecurityKeyTests.The_application_is_told_when_the_server_would_take_the_key",
        ],
    ),
    Fault(
        "F42",
        "Ssh/Authentication/SshAuthenticatorAgent.cs",
        """            completion.SetResult();""",
        """            if (!Planted.On("F42")) completion.SetResult();""",
        [
            "SshAuthenticatorSecurityKeyTests.What_the_callback_throws_ends_the_login_before_the_agent_is_asked",
        ],
    ),
    Fault(
        "F43",
        "Ssh/Authentication/SshAuthenticatorAgent.cs",
        """static late => Close(late.Client), limit)""",
        """static late => Close(late.Client), Planted.On("F43") ? null : limit)""",
        [
            "SshAuthenticatorAgentCertificateTests.All_that_comes_before_the_list_has_one_limit",
        ],
    ),
    Fault(
        "F44",
        "Ssh/Authentication/SshAuthenticatorAgent.cs",
        """            if (Walk.HasDeclined(offer.Shown.Key))""",
        """            if (!Planted.On("F44") && Walk.HasDeclined(offer.Shown.Key))""",
        [
            "SshAuthenticatorAgentCertificateTests.A_key_that_was_declined_is_asked_for_once_in_a_walk",
        ],
    ),
    Fault(
        "F45",
        "Ssh/Authentication/SshAuthenticatorAgent.cs",
        """IsDeclined: reason == SshAgentError.Refused,""",
        """IsDeclined: Planted.On("F45") || reason == SshAgentError.Refused,""",
        [
            "SshAuthenticatorAgentTests.A_key_that_the_agent_does_not_sign_with_is_passed_over",
        ],
    ),
    Fault(
        "F51",
        "Ssh/Transport/SshTransportExchange.cs",
        """            if (shown.KeyType != agreedType)""",
        """            if (!Planted.On("F51") && shown.KeyType != agreedType)""",
        [
            "SshTransportCertificateTests.What_is_no_certificate_or_not_the_hosts_ends_the_connect_before_anybody_is_asked",
        ],
    ),
    Fault(
        "F52",
        "Ssh/KnownHosts/KnownHostsVerifier.cs",
        """            return await _file.TryAddAsync(context, shown, HashNewHosts)""",
        """            if (Planted.On("F52") && context.Certificate is { } stored) context = context with { Key = SshPublicKey.FromBlob(stored.Blob.Span) };
            return await _file.TryAddAsync(context, shown, HashNewHosts)""",
        [
            "KnownHostsCertificateTests.The_key_is_stored_and_never_its_certificate_or_an_authority",
        ],
    ),
    Fault(
        "F54",
        "Ssh/Keys/SshCertificate.cs",
        """            names.Add(ReadText(reader.ReadString(), "The name of an option"));""",
        """            names.Add(Planted.On("F54") ? reader.ReadText() : ReadText(reader.ReadString(), "The name of an option"));""",
        [
            "SshCertificateTests.A_NUL_in_the_name_of_an_option_is_malformed",
        ],
    ),
    Fault(
        "F55",
        "Ssh/KnownHosts/KnownHostsFileFinding.cs",
        """                _unreadRevocations.Add(TextOf(file.Path, number));""",
        """                if (!Planted.On("F55")) _unreadRevocations.Add(TextOf(file.Path, number));""",
        [
            "KnownHostsCertificateTests.A_line_that_should_revoke_and_cannot_be_read_is_named_in_a_warning",
        ],
    ),
    Fault(
        "F56",
        "Ssh/Transport/SshTransportReceiver.cs",
        """            AuthoritySignatures = algorithms.AuthoritySignaturesInEffect,""",
        """            AuthoritySignatures = Planted.On("F56")
                ? SshSignatureAlgorithms.ForCertificates
                : algorithms.AuthoritySignaturesInEffect,""",
        [
            "SshTransportCertificateTests.What_the_verifier_trusts_is_held_to_the_clock_and_the_policy_of_the_connection",
            "SshTransportCertificateTests.The_verifier_judges_by_what_the_connection_asks_of_an_authority",
        ],
    ),
    Fault(
        "F57",
        "Ssh/KnownHosts/KnownHostsVerifier.cs",
        """                    if (!judgement.IsQuestion(outcome.Status, outcome.Problem))""",
        """                    if (!Planted.On("F57") && !judgement.IsQuestion(outcome.Status, outcome.Problem))""",
        [
            "KnownHostsCertificateTests.A_yes_to_one_certificate_is_none_to_another_that_has_come_to_be_judged_otherwise",
        ],
    ),
    Fault(
        "F46",
        "Ssh/SshHostResolverTrust.cs",
        """            { Status: HostKeyStatus.Unknown, CertificateProblem: null } => ValueTask""",
        """            { Status: HostKeyStatus.Unknown } when Planted.On("F46") => ValueTask.FromResult(HostKeyAnswer.AcceptAndRemember),
            { Status: HostKeyStatus.Unknown, CertificateProblem: null } => ValueTask""",
        [
            "SshHostResolverTrustTests.The_key_of_a_new_host_that_an_authority_covers_is_not_stored_unasked",
            "SshHostResolverCertificateTests.A_new_host_is_stored_unasked_unless_an_authority_covers_it",
        ],
    ),
    Fault(
        "F47",
        "Ssh/SshHostResolverAlgorithms.cs",
        """        return (Take(known, isCertificate: false), Take(known, isCertificate: true));""",
        """        if (Planted.On("F47"))
        {
            SshSignatureAlgorithm[] keys = Take(known, isCertificate: false);
            SshSignatureAlgorithm[] certificates = Take(known, isCertificate: true);
            return (keys.Length > 0 ? keys : modernKeys, certificates.Length > 0 ? certificates : modernCertificates);
        }

        return (Take(known, isCertificate: false), Take(known, isCertificate: true));""",
        [
            "SshHostResolverAlgorithmsTests.Each_list_works_on_the_one_of_the_module",
            "SshHostResolverCertificateTests.A_host_without_a_certificate_is_not_reached_where_the_lines_take_nothing_else",
            "SshHostResolverCertificateTests.A_login_uses_a_certificate_as_far_as_the_lines_allow",
        ],
    ),
    Fault(
        "F48",
        "Ssh/SshHostResolverLogin.cs",
        """files.AreCertificatesNamed ? readAgain""",
        """files.AreCertificatesNamed || Planted.On("F48") ? readAgain""",
        ["SshHostResolverCertificateTests.An_old_key_file_with_a_certificate_beside_it_asks_nobody_before_the_server_has_judged"],
    ),
    Fault(
        "F53",
        "Ssh/Transport/SshTransportHandshake.cs",
        """        return decision == HostKeyDecision.AcceptCertificate ? info""",
        """        return decision == HostKeyDecision.AcceptCertificate || Planted.On("F53") ? info""",
        ["SshConnectionCertificateTests.The_connection_names_the_certificate_that_vouched_for_the_host"],
    ),
    Fault(
        "F49",
        "Ssh/SshHostResolverLogin.cs",
        """                        ReadAgainAsync(lines, resolver.Logger, token);""",
        """                        Planted.On("F49")
                            ? Task.FromResult(new SshLoginFiles(files.PublicHalves, files.Certificates))
                            : ReadAgainAsync(lines, resolver.Logger, token);""",
        [
            "SshHostResolverRenewalTests.A_certificate_renewed_on_disk_is_found_when_a_connection_comes_back",
            "SshHostResolverRenewalTests.A_key_replaced_with_its_certificate_is_found_when_a_connection_comes_back",
            "SshHostResolverRenewalTests.The_certificates_of_a_jump_host_and_of_the_host_behind_it_are_read_again",
        ],
    ),
    Fault(
        "F50",
        "Ssh/SshHostResolverLogin.cs",
        """            .ReadAsync(lines, PassOver, logger, cancellationToken)""",
        """            .ReadAsync(
                lines,
                Planted.On("F50") ? static (_, reason) => throw new IOException(reason) : PassOver,
                logger,
                cancellationToken
            )""",
        ["SshHostResolverRenewalTests.A_certificate_file_that_cannot_be_read_at_a_later_login_is_passed_over"],
    ),
]


def stop(message, code=2):
    print(message, file=sys.stderr)
    sys.exit(code)


def read(path):
    return (ROOT / path).read_bytes().decode("utf-8")


def write(path, text):
    (ROOT / path).write_bytes(text.encode("utf-8"))


def put_back():
    """Gives every file its own text again, unless somebody has changed the planted one since."""
    if not KEPT.exists():
        return
    changed = []
    for path, (own, planted) in json.loads(KEPT.read_text(encoding="utf-8")).items():
        there = read(path) if (ROOT / path).exists() else None
        if there == own:
            continue
        if there != planted:
            changed.append(path)
        elif own is None:
            (ROOT / path).unlink()
        else:
            write(path, own)
    if changed:
        stop(f"changed while a fault was planted in them; mend them by hand, then delete {KEPT}: {', '.join(changed)}", 1)
    KEPT.unlink()


def plant(faults):
    """The own and the planted text of each file, by its path."""
    texts, bad = {}, []
    places = {}
    for fault in faults:
        path = MODULE + fault.file
        own = read(path)
        crlf = "\r\n" in own
        text, new = (one.replace("\n", "\r\n") if crlf else one for one in (fault.text, fault.replacement))
        if own.count(text) != 1:
            bad.append(f"{fault.id}: its text stands {own.count(text)} times in {path}")
            continue
        if f'Planted.On("{fault.id}")' not in new:
            bad.append(f"{fault.id}: its replacement does not ask Planted.On(\"{fault.id}\")")
        places.setdefault(path, []).append((own.index(text), text, new, fault.id))
    for path, found in places.items():
        own = planted = read(path)
        end = len(own)
        for start, text, new, fault in sorted(found, reverse=True):
            if start + len(text) > end:
                bad.append(f"{fault}: its text overlaps with that of another fault in {path}")
            planted = planted[:start] + new + planted[start + len(text):]
            end = start
        texts[path] = (own, planted)
    if bad:
        stop("\n".join(bad), 1)
    texts[SWITCH] = (None, SWITCH_TEXT)
    return texts


def run_host(name, tests, fault):
    """Runs the tests, a fault switched on or none, and gives how each row of each ended."""
    journal = OUT / f"{name}.journal"
    journal.unlink(missing_ok=True)
    arguments = [part for test in tests for part in ("--filter", f".{test}")]
    environment = dict(os.environ, DARKRAISE_PLANTED=fault or "")
    with open(OUT / f"{name}.log", "wb") as log:
        command = ["dotnet", str(HOST), *arguments, "--journal", str(journal)]
        try:
            code = subprocess.run(command, cwd=ROOT, env=environment, stdout=log, stderr=log, timeout=150).returncode
        except subprocess.TimeoutExpired:
            code = "no end after 150 s"
    ended = {test: [] for test in tests}
    if journal.exists():
        for line in journal.read_text(encoding="utf-8", errors="replace").split("\n"):
            cells = line.split("\t")
            if cells[0] == "end":
                test = ".".join(cells[1].split("[")[0].split(".")[-2:])
                if test in ended:
                    ended[test].append(cells[2])
    return code, ended


def judge(wanted):
    """Inside the queue: the runs. `wanted` is [[fault, [tests]], …]."""
    bad = []
    everything = sorted({test for _, tests in wanted for test in tests})
    code, ended = run_host("none", everything, None)
    for test in everything:
        if not ended[test] or set(ended[test]) != {"Passed"}:
            bad.append(f"no fault: {test} is not green: {sorted(set(ended[test])) or 'it did not run'}")
    if code != 0 and not bad:
        bad.append(f"no fault: the tests ended with {code} (artifacts/planted/none.log)")
    if bad:
        print("\n".join(bad))
        return 1

    def one(entry):
        fault, tests = entry
        started = time.monotonic()
        code, ended = run_host(fault, tests, fault)
        found = [f"{fault}: {test} stays green" for test in tests if "Failed" not in ended[test]]
        if code != 1 and not found:
            found.append(f"{fault}: the tests ended with {code} and not with 1 (artifacts/planted/{fault}.log)")
        return fault, found, time.monotonic() - started

    with concurrent.futures.ThreadPoolExecutor(AT_A_TIME) as pool:
        for fault, found, seconds in pool.map(one, wanted):
            print("\n".join(found) if found else f"{fault}: found, {seconds:.0f} s", flush=True)
            bad += found
    return 1 if bad else 0


def pick(arguments):
    known = {fault.id for fault in FAULTS}
    if not arguments:
        return known
    if arguments[0] == "--phase":
        if len(arguments) != 2 or not arguments[1].isdigit():
            stop(__doc__)
        rows = re.findall(r"^\| (F\d+) \|.*\| (\d+) \|\s*$", (HERE / "planted.md").read_text(encoding="utf-8"), re.M)
        ids = {fault for fault, phase in rows if phase == arguments[1]}
        if not ids:
            stop(f"planted.md gives phase {arguments[1]} no fault")
    else:
        ids = set(arguments)
    if ids - known:
        stop(f"no entry for {', '.join(sorted(ids - known))}")
    return ids


def queued(name, command, environment=None):
    """Runs a command that waits for its turn, again while the PC stays busy; its output goes to a log and is given back."""
    for _ in range(4):
        with open(OUT / f"{name}.log", "wb") as log:
            code = subprocess.run(command, cwd=ROOT, stdout=log, stderr=subprocess.STDOUT, env=environment).returncode
        if code != 75:
            break
    return code, (OUT / f"{name}.log").read_text(encoding="utf-8", errors="replace")


def shell():
    """The bash that runs the repository's scripts. On Windows it is that of Git: another one on the path belongs to WSL."""
    if os.name != "nt":
        return "bash"
    git = pathlib.Path(subprocess.run(["git", "--exec-path"], capture_output=True, text=True, check=True).stdout.strip())
    return str(next(parent / "bin/bash.exe" for parent in git.parents if (parent / "bin/bash.exe").exists()))


def main():
    arguments = sys.argv[1:]
    if arguments[:1] == ["--inside"]:
        return judge(json.loads((OUT / "wanted.json").read_text(encoding="utf-8")))
    ids = pick(arguments)
    OUT.mkdir(parents=True, exist_ok=True)
    if KEPT.exists():
        print("the last run was killed: its files are put back first")
        put_back()
    faults = [fault for fault in FAULTS if fault.id in ids]
    texts = plant(faults)
    changed = subprocess.run(
        ["git", "status", "--porcelain", "--", *texts], cwd=ROOT, capture_output=True, text=True, check=True
    ).stdout
    if changed:
        stop(f"commit these first, or put them back:\n{changed}")
    wanted = {fault.id: fault.tests for fault in faults}
    for fault in faults:
        if fault.tests != wanted[fault.id] or not fault.tests:
            stop(f"{fault.id}: its entries name no tests, or not the same", 1)
    (OUT / "wanted.json").write_text(json.dumps(list(wanted.items())), encoding="utf-8")

    bash, started = shell(), time.monotonic()
    for sign in (signal.SIGINT, signal.SIGTERM):
        signal.signal(sign, lambda *_: sys.exit(130))
    KEPT.write_text(json.dumps(texts), encoding="utf-8")
    try:
        for path, (_, planted) in texts.items():
            write(path, planted)
        code, said = queued("build", [bash, "tools/remote-check.sh", "--list"])
        if code != 0:
            print(said[-6000:])
            print("the planted module does not compile")
            return 1
        print(f"{len(wanted)} faults in one build after {time.monotonic() - started:.0f} s")
        # The program is built, so its sources can go back before the runs.
    finally:
        put_back()
    command = [bash, "tools/dq/dq", "--limit", "900", sys.executable, str(pathlib.Path(__file__).resolve()), "--inside"]
    if os.name != "nt":
        command = command[4:]
    else:
        command[1:2] = ["-c", 'exec tools/dq/dq "$@"', "dq"]
    code, said = queued("runs", command)
    print(said.strip())
    print(f"{'every fault was found' if code == 0 else 'NOT every fault was found'} after {time.monotonic() - started:.0f} s")
    return 0 if code == 0 else 1


if __name__ == "__main__":
    sys.exit(main())
