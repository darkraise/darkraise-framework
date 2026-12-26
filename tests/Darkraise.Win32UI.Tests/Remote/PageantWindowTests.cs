using System.Buffers.Binary;
using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using Darkraise.Remote;
using Darkraise.Win32UI.Remote;

namespace Darkraise.Win32UI.Tests.Remote;

// The walk over scripted windows, and the exchange with a delegate in the place of the message. No window is made here.
public sealed class PageantWindowTests
{
    // HWND_MESSAGE, the parent of the windows that only take messages.
    private const nint MessageOnly = -3;

    private const int MappingSize = 262_144;

    [Fact]
    public void A_window_of_somebody_else_does_not_hide_ours()
    {
        List<nint> asked = [];

        nint found = PageantWindow.FirstOf(
            Windows(topLevel: [10, 20, 30], messageOnly: [40]),
            window =>
            {
                asked.Add(window);
                return window == 20;
            }
        );

        Assert.Equal((nint)20, found);
        Assert.Equal([10, 20], asked);
    }

    [Fact]
    public void The_windows_that_only_take_messages_come_after_the_top_level_ones()
    {
        nint found = PageantWindow.FirstOf(Windows(topLevel: [10, 20], messageOnly: [30, 40]), window => window == 40);

        Assert.Equal((nint)40, found);
    }

    [Fact]
    public void No_window_of_ours_gives_0()
    {
        Assert.Equal((nint)0, PageantWindow.FirstOf(Windows(topLevel: [], messageOnly: []), _ => true));
        Assert.Equal((nint)0, PageantWindow.FirstOf(Windows(topLevel: [10], messageOnly: [20]), _ => false));
    }

    // Another program can make windows as fast as they are looked at, or have the walk go round in a circle.
    [Fact]
    public void A_walk_without_an_end_is_left()
    {
        List<nint> parents = [];
        int asked = 0;

        nint found = PageantWindow.FirstOf(
            (parent, _) =>
            {
                parents.Add(parent);
                return parents.Count;
            },
            _ =>
            {
                asked++;
                return false;
            }
        );

        Assert.Equal((nint)0, found);
        Assert.Equal(128, asked);
        Assert.InRange(parents.Count(parent => parent == 0), 64, 65);
        Assert.InRange(parents.Count(parent => parent == MessageOnly), 64, 65);
    }

    [Fact]
    public void The_request_goes_through_shared_memory_and_the_answer_comes_back_the_same_way()
    {
        byte[] request = FakePageant.WithLength([13, 1, 2, 3, 4, 5, 6, 7, 8]);
        byte[] answer = FakePageant.WithLength([14, 9]);
        List<byte[]> asked = [];

        byte[] received = PageantWindow.Exchange(
            request,
            mapping =>
            {
                asked.Add(FakePageant.Answer(mapping, answer));
                return true;
            }
        );

        Assert.Equal(request, Assert.Single(asked));
        Assert.Equal(answer, received);
    }

    [Fact]
    public void The_longest_request_and_the_longest_answer_fill_the_memory()
    {
        byte[] request = new byte[MappingSize];
        new Random(1).NextBytes(request);
        BinaryPrimitives.WriteInt32BigEndian(request, MappingSize - 4);
        byte[] answer = [.. request];
        answer.AsSpan(4).Reverse();
        List<byte[]> asked = [];

        byte[] received = PageantWindow.Exchange(
            request,
            mapping =>
            {
                asked.Add(FakePageant.Answer(mapping, answer));
                return true;
            }
        );

        Assert.Equal(request, Assert.Single(asked));
        Assert.Equal(answer, received);
    }

    // Pageant refuses memory that is not its user's, and nobody else is to read a request.
    [Fact]
    public void The_memory_belongs_to_the_user_and_is_open_to_nobody_else()
    {
        List<IdentityReference?> owners = [];
        List<string> rules = [];
        List<long> sizes = [];

        _ = PageantWindow.Exchange(
            FakePageant.ListRequest,
            name =>
            {
                using (MemoryMappedFile mapping = MemoryMappedFile.OpenExisting(name, MemoryMappedFileRights.ReadPermissions))
                {
                    var security = new MappingSecurity(mapping.SafeMemoryMappedFileHandle);
                    owners.Add(security.GetOwner(typeof(SecurityIdentifier)));
                    foreach (AccessRule rule in security.GetAccessRules(true, true, typeof(SecurityIdentifier)))
                    {
                        rules.Add($"{rule.AccessControlType} {rule.IdentityReference.Value}");
                    }
                }

                using (MemoryMappedFile mapping = MemoryMappedFile.OpenExisting(name, MemoryMappedFileRights.ReadWrite))
                using (MemoryMappedViewAccessor view = mapping.CreateViewAccessor())
                {
                    sizes.Add(view.Capacity);
                }

                _ = FakePageant.Answer(name, FakePageant.WithLength([12]));
                return true;
            }
        );

        Assert.Equal(FakePageant.User, Assert.Single(owners));
        Assert.Equal($"Allow {FakePageant.User.Value}", Assert.Single(rules));
        Assert.Equal(MappingSize, Assert.Single(sizes));
    }

    [Fact]
    public void Each_exchange_has_memory_of_its_own_that_is_gone_afterwards()
    {
        List<string> names = [];
        for (int i = 0; i < 2; i++)
        {
            _ = PageantWindow.Exchange(
                FakePageant.ListRequest,
                mapping =>
                {
                    names.Add(mapping);
                    _ = FakePageant.Answer(mapping, FakePageant.WithLength([12]));
                    return true;
                }
            );
        }

        Assert.NotEqual(names[0], names[1]);
        Assert.All(
            names,
            name =>
            {
                Assert.Matches("^PageantRequest[0-9A-Fa-f]{32}$", name);
                AssertIsGone(name);
            }
        );
    }

    [Fact]
    public void A_request_that_nobody_answers_may_be_asked_again()
    {
        List<string> names = [];

        RemoteConnectionException error = Assert.Throws<RemoteConnectionException>(() =>
            PageantWindow.Exchange(
                FakePageant.ListRequest,
                mapping =>
                {
                    names.Add(mapping);
                    return false;
                }
            )
        );

        Assert.Equal("Pageant did not answer the request.", error.Message);
        Assert.True(error.IsTransient);
        AssertIsGone(Assert.Single(names));
    }

    [Theory]
    [InlineData(0u)]
    [InlineData(262_141u)]
    [InlineData(0x80000000u)]
    [InlineData(uint.MaxValue)]
    public void An_answer_of_a_length_that_no_message_has_is_refused(uint length)
    {
        byte[] answer = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(answer, length);
        List<string> names = [];

        RemoteProtocolException error = Assert.Throws<RemoteProtocolException>(() =>
            PageantWindow.Exchange(
                FakePageant.ListRequest,
                mapping =>
                {
                    names.Add(mapping);
                    _ = FakePageant.Answer(mapping, answer);
                    return true;
                }
            )
        );

        Assert.Contains("answer", error.Message, StringComparison.Ordinal);
        Assert.Contains($" {length} ", error.Message, StringComparison.Ordinal);
        AssertIsGone(Assert.Single(names));
    }

    [Fact]
    public void The_memory_goes_too_when_the_message_throws()
    {
        List<string> names = [];
        var failure = new InvalidOperationException("Nothing was sent.");

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() =>
            PageantWindow.Exchange(
                FakePageant.ListRequest,
                mapping =>
                {
                    names.Add(mapping);
                    throw failure;
                }
            )
        );

        Assert.Same(failure, error);
        AssertIsGone(Assert.Single(names));
    }

    // What FindWindowExW does: the window behind `previous` under `parent`, or 0.
    private static Func<nint, nint, nint> Windows(nint[] topLevel, nint[] messageOnly) =>
        (parent, previous) =>
        {
            Assert.Contains(parent, new[] { 0, MessageOnly });
            nint[] windows = parent == 0 ? topLevel : messageOnly;
            int next = previous == 0 ? 0 : Array.IndexOf(windows, previous) + 1;
            return next < windows.Length ? windows[next] : 0;
        };

    private static void AssertIsGone(string mapping) =>
        Assert.Throws<FileNotFoundException>(() => MemoryMappedFile.OpenExisting(mapping));

    private sealed class MappingSecurity(SafeHandle mapping)
        : ObjectSecurity<MemoryMappedFileRights>(
            isContainer: false,
            ResourceType.KernelObject,
            mapping,
            AccessControlSections.Owner | AccessControlSections.Access
        );
}
