using System.Collections.ObjectModel;
using Darkraise.Data;
using Darkraise.Data.ChangeTracking;
using Darkraise.Data.Drivers;
using Darkraise.Tests.Data.Saving.Fakes;
using Rel = Darkraise.Data.Testing.Model.Relationships;

namespace Darkraise.Tests.Data.Saving;

// An edit, a save that a later entry refuses, then the application taking the edit back. A detection applies its
// changes in the entries' order, so the edits of entries attached before the refusing one were applied when it threw;
// with the refusing entry attached first nothing was, and everything ends as it was before the edit.
public sealed partial class FixupTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_reference_set_back_after_a_refused_save_is_not_saved(bool refuserFirst)
    {
        await using Rel.ShopContext context = OpenShop();
        (Rel.Customer first, Rel.Customer second, Rel.Order order, Rel.Customer refuser) = Seed(context, refuserFirst ? 0 : 3);

        order.Customer = second;
        await RefuseAsync(context, refuser);
        order.Customer = first;

        AssertOwned(context, order, refuserFirst ? EntityState.Unchanged : EntityState.Modified, first, second);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task An_order_moved_back_through_both_collections_after_a_refused_save_is_not_saved(bool refuserFirst)
    {
        await using Rel.ShopContext context = OpenShop();
        (Rel.Customer first, Rel.Customer second, Rel.Order order, Rel.Customer refuser) = Seed(context, refuserFirst ? 0 : 3);

        first.Orders.Remove(order);
        second.Orders.Add(order);
        await RefuseAsync(context, refuser);
        second.Orders.Remove(order);
        first.Orders.Add(order);

        AssertOwned(context, order, refuserFirst ? EntityState.Unchanged : EntityState.Modified, first, second);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task An_order_taken_out_of_the_collection_it_was_added_to_after_a_refused_save_is_orphaned(bool refuserFirst)
    {
        var source = new ScriptedSource();
        await using Rel.ShopContext context = OpenShop(source);
        (Rel.Customer first, Rel.Customer second, Rel.Order order, Rel.Customer refuser) = Seed(context, refuserFirst ? 0 : 3);

        second.Orders.Add(order);
        await RefuseAsync(context, refuser);
        second.Orders.Remove(order);

        if (refuserFirst)
        {
            AssertOwned(context, order, EntityState.Unchanged, first, second);
            return;
        }
        Assert.Equal(EntityState.Modified, Detected(context, order));
        await AssertDeletedBySaveAsync(context, source, order);
    }

    // The orphan waits for the save, so a collection that takes it in again keeps its row.
    [Fact]
    public async Task An_orphaned_order_put_back_into_its_old_collection_keeps_its_row()
    {
        await using Rel.ShopContext context = OpenShop();
        (Rel.Customer first, Rel.Customer second, Rel.Order order, Rel.Customer refuser) = Seed(context, 3);

        second.Orders.Add(order);
        await RefuseAsync(context, refuser);
        second.Orders.Remove(order);
        Assert.Equal(EntityState.Modified, Detected(context, order));
        first.Orders.Add(order);

        AssertOwned(context, order, EntityState.Modified, first, second);
    }

    [Fact]
    public async Task An_order_put_into_its_old_collection_in_the_same_step_keeps_its_row()
    {
        await using Rel.ShopContext context = OpenShop();
        (Rel.Customer first, Rel.Customer second, Rel.Order order, Rel.Customer refuser) = Seed(context, 3);

        second.Orders.Add(order);
        await RefuseAsync(context, refuser);
        second.Orders.Remove(order);
        first.Orders.Add(order);

        AssertOwned(context, order, EntityState.Modified, first, second);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task An_order_put_back_into_its_collection_after_a_refused_save_stays(bool refuserFirst)
    {
        await using Rel.ShopContext context = OpenShop();
        (Rel.Customer first, Rel.Customer second, Rel.Order order, Rel.Customer refuser) = Seed(context, refuserFirst ? 0 : 3);

        first.Orders.Remove(order);
        await RefuseAsync(context, refuser);
        first.Orders.Add(order);

        AssertOwned(context, order, EntityState.Unchanged, first, second);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_new_order_taken_out_after_a_refused_save_is_not_inserted(bool refuserFirst)
    {
        await using Rel.ShopContext context = OpenShop();
        (Rel.Customer first, Rel.Customer second, Rel.Order order, Rel.Customer refuser) = Seed(context, refuserFirst ? 0 : 3);
        var fresh = new Rel.Order { PlacedOn = Placed };

        second.Orders.Add(fresh);
        await RefuseAsync(context, refuser);
        second.Orders.Remove(fresh);

        Assert.Equal(refuserFirst ? EntityState.Detached : EntityState.Added, Detected(context, fresh));
        AssertOwned(context, order, EntityState.Unchanged, first, second);
        Assert.Equal(0, await context.SaveChangesAsync());
        Assert.Equal(EntityState.Detached, context.Entry(fresh).State);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task An_existing_order_taken_out_after_a_refused_save_is_orphaned(bool refuserFirst)
    {
        var source = new ScriptedSource();
        await using Rel.ShopContext context = OpenShop(source);
        (_, Rel.Customer second, _, Rel.Customer refuser) = Seed(context, refuserFirst ? 0 : 3);
        var existing = new Rel.Order
        {
            Id = 11,
            CustomerId = 1,
            PlacedOn = Placed,
        };

        second.Orders.Add(existing);
        await RefuseAsync(context, refuser);
        second.Orders.Remove(existing);

        if (refuserFirst)
        {
            Assert.Equal(EntityState.Detached, Detected(context, existing));
            return;
        }
        Assert.Equal(EntityState.Modified, Detected(context, existing));
        await AssertDeletedBySaveAsync(context, source, existing);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_foreign_key_set_back_after_a_refused_save_is_not_saved(bool refuserFirst)
    {
        await using Rel.ShopContext context = OpenShop();
        (Rel.Customer first, Rel.Customer second, Rel.Order order, Rel.Customer refuser) = Seed(context, refuserFirst ? 0 : 3);

        order.CustomerId = 2;
        await RefuseAsync(context, refuser);
        order.CustomerId = 1;

        AssertOwned(context, order, EntityState.Unchanged, first, second);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_tag_taken_out_after_a_refused_save_leaves_no_join_row(bool refuserFirst)
    {
        await using Rel.BlogContext context = OpenBlog();
        var post = new Rel.Post { Id = 7 };
        var tag = new Rel.Tag { Id = 1 };
        Rel.Post refuser = Seed(context, refuserFirst, post, tag);

        post.Tags.Add(tag);
        await RefuseAsync(context, refuser);
        post.Tags.Remove(tag);
        context.StateManager.DetectChanges();

        Assert.Equal(["9, 99 Unchanged"], JoinRowStates(context, "PostTag"));
    }

    // At 2 the refusal falls between the two gains: the collection's, which sets the reference the application set
    // already, then the reference's own.
    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task A_reference_and_a_collection_taken_back_after_a_refused_save_are_not_saved(int refuserAt)
    {
        await using Rel.ShopContext context = OpenShop();
        (Rel.Customer first, Rel.Customer second, Rel.Order order, Rel.Customer refuser) = Seed(context, refuserAt);

        order.Customer = second;
        second.Orders.Add(order);
        await RefuseAsync(context, refuser);
        order.Customer = first;
        second.Orders.Remove(order);

        AssertOwned(context, order, refuserAt == 0 ? EntityState.Unchanged : EntityState.Modified, first, second);
    }

    [Fact]
    public async Task A_profile_refused_its_new_customer_keeps_its_old_one()
    {
        await using Rel.ShopContext context = OpenShop();
        var a = new Rel.Customer
        {
            Id = 1,
            Profile = new Rel.Profile { CustomerId = 1 },
        };
        var b = new Rel.Customer
        {
            Id = 2,
            Profile = new Rel.Profile { CustomerId = 2 },
        };
        context.Attach(a);
        context.Attach(b);
        Rel.Profile pr1 = a.Profile;
        Rel.Profile pr2 = b.Profile;

        a.Profile = pr2;
        await Assert.ThrowsAsync<InvalidOperationException>(() => context.SaveChangesAsync());
        a.Profile = pr1;

        Assert.Equal((EntityState.Unchanged, EntityState.Unchanged), (Detected(context, pr1), context.Entry(pr2).State));
        Assert.Equal((1, 2), (pr1.CustomerId, pr2.CustomerId));
        Assert.Equal((a, b), (pr1.Customer, pr2.Customer));
        Assert.Same(pr2, b.Profile);
    }

    [Fact]
    public async Task Boxes_put_back_after_a_setter_refused_their_removal_keep_their_crate()
    {
        await using var context = new CrateContext(Scripted.Options<CrateContext>(new ScriptedSource()));
        var loose = new Box { Id = 1, CrateId = 1 };
        var stuck = new Box { Id = 2, CrateId = 1 };
        var crate = new Crate { Id = 1, Boxes = { loose, stuck } };
        context.Attach(crate);
        stuck.Stick();

        crate.Boxes.Remove(loose);
        crate.Boxes.Remove(stuck);
        await Assert.ThrowsAsync<InvalidOperationException>(() => context.SaveChangesAsync());
        crate.Boxes.Add(loose);
        crate.Boxes.Add(stuck);

        Assert.Equal((EntityState.Modified, (int?)1), (Detected(context, loose), loose.CrateId));
        Assert.Equal((EntityState.Unchanged, (int?)1), (context.Entry(stuck).State, stuck.CrateId));
        Assert.Equal((crate, crate), (loose.Crate, stuck.Crate));
    }

    // Required with Cascade, the box the refused detection severed waits for the save, so putting it back keeps its row.
    [Fact]
    public async Task Boxes_of_a_required_crate_put_back_after_a_setter_refused_their_removal_keep_their_rows()
    {
        var source = new ScriptedSource();
        await using var context = new RequiredCrateContext(Scripted.Options<RequiredCrateContext>(source));
        var loose = new Box { Id = 1, CrateId = 1 };
        var stuck = new Box { Id = 2, CrateId = 1 };
        var crate = new Crate { Id = 1, Boxes = { loose, stuck } };
        context.Attach(crate);
        stuck.Stick();

        crate.Boxes.Remove(loose);
        crate.Boxes.Remove(stuck);
        await Assert.ThrowsAsync<InvalidOperationException>(() => context.SaveChangesAsync());
        crate.Boxes.Add(loose);
        crate.Boxes.Add(stuck);

        Assert.Equal((EntityState.Unchanged, (int?)1), (Detected(context, loose), loose.CrateId));
        Assert.Equal((EntityState.Unchanged, (int?)1), (context.Entry(stuck).State, stuck.CrateId));
        Assert.Equal((crate, crate), (loose.Crate, stuck.Crate));
        Assert.Equal(0, await context.SaveChangesAsync());
        Assert.Empty(source.Sent);
    }

    [Fact]
    public async Task A_required_crate_key_set_to_null_and_back_keeps_the_box()
    {
        var source = new ScriptedSource(ScriptStep.Rows(new StatementResult(1)));
        await using var context = new RequiredCrateContext(Scripted.Options<RequiredCrateContext>(source));
        var box = new Box { Id = 1, CrateId = 1 };
        var crate = new Crate { Id = 1, Boxes = { box } };
        context.Attach(crate);

        box.CrateId = null;
        Assert.Equal(EntityState.Modified, Detected(context, box));
        Assert.Null(box.Crate);
        box.CrateId = 1;

        Assert.Equal((EntityState.Modified, (int?)1), (Detected(context, box), box.CrateId));
        Assert.Same(crate, box.Crate);
        Assert.Same(box, Assert.Single(crate.Boxes));
        Assert.Equal(1, await context.SaveChangesAsync());
        Assert.StartsWith("UPDATE", Assert.Single(Assert.Single(source.Sent)), StringComparison.Ordinal);
        Assert.Contains((ScalarKind.Int32, (object?)1), source.Parameters[0]);
    }

    // The setter refused the severing the removal asked for, so the removal was not applied and the next save sees it again.
    [Fact]
    public async Task A_box_whose_setter_refused_its_removal_is_refused_again_when_saved_unchanged()
    {
        var source = new ScriptedSource();
        await using var context = new CrateContext(Scripted.Options<CrateContext>(source));
        var stuck = new Box { Id = 2, CrateId = 1 };
        var crate = new Crate { Id = 1, Boxes = { stuck } };
        context.Attach(crate);
        stuck.Stick();

        crate.Boxes.Remove(stuck);
        await Assert.ThrowsAsync<InvalidOperationException>(() => context.SaveChangesAsync());
        await Assert.ThrowsAsync<InvalidOperationException>(() => context.SaveChangesAsync());

        Assert.Equal((EntityState.Unchanged, (int?)1), (context.Entry(stuck).State, stuck.CrateId));
        Assert.Empty(source.Sent);
    }

    [Fact]
    public async Task A_box_whose_setter_refused_its_removal_leaves_its_crate_once_unstuck()
    {
        var source = new ScriptedSource(ScriptStep.Rows(new StatementResult(1)));
        await using var context = new CrateContext(Scripted.Options<CrateContext>(source));
        var stuck = new Box { Id = 2, CrateId = 1 };
        var crate = new Crate { Id = 1, Boxes = { stuck } };
        context.Attach(crate);
        stuck.Stick();

        crate.Boxes.Remove(stuck);
        await Assert.ThrowsAsync<InvalidOperationException>(() => context.SaveChangesAsync());
        stuck.Unstick();

        Assert.Equal(1, await context.SaveChangesAsync());
        string sql = Assert.Single(Assert.Single(source.Sent));
        Assert.StartsWith("UPDATE", sql, StringComparison.Ordinal);
        Assert.Contains((ScalarKind.Int32, (object?)null), source.Parameters[0]);
        Assert.Equal((EntityState.Unchanged, (int?)null, (Crate?)null), (context.Entry(stuck).State, stuck.CrateId, stuck.Crate));
    }

    // The move had copied the new crate's key when the setter refused; a plain detection does not take that back, so the
    // removal from the old crate must stay recorded for the move back to be seen.
    [Fact]
    public async Task A_box_moved_back_after_its_setter_refused_the_move_keeps_its_crate()
    {
        var source = new ScriptedSource(ScriptStep.Rows(new StatementResult(1)));
        await using var context = new CrateContext(Scripted.Options<CrateContext>(source));
        var stuck = new Box { Id = 5, CrateId = 1 };
        var first = new Crate { Id = 1, Boxes = { stuck } };
        var second = new Crate { Id = 2 };
        context.Attach(first);
        context.Attach(second);
        stuck.Stick();

        first.Boxes.Remove(stuck);
        second.Boxes.Add(stuck);
        await Assert.ThrowsAsync<InvalidOperationException>(() => context.SaveChangesAsync());
        second.Boxes.Remove(stuck);
        first.Boxes.Add(stuck);

        Assert.Equal(1, await context.SaveChangesAsync());
        Assert.Contains((ScalarKind.Int32, (object?)1), source.Parameters[0]);
        Assert.DoesNotContain((ScalarKind.Int32, (object?)2), source.Parameters[0]);
        Assert.Equal((EntityState.Unchanged, (int?)1, first), (context.Entry(stuck).State, stuck.CrateId, stuck.Crate));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_passport_set_back_after_a_refused_save_keeps_it_and_orphans_the_other(bool refuserFirst)
    {
        var source = new ScriptedSource();
        await using Rel.ShopContext context = OpenShop(source);
        (Rel.Customer a, Rel.Customer b, Rel.Passport? p11, Rel.Passport? p12, Rel.Customer refuser) = Seed(
            context,
            refuserFirst,
            bFirst: false,
            aHolds: true,
            bHolds: true
        );

        a.Passport = p12;
        await RefuseAsync(context, refuser);
        a.Passport = p11;

        if (refuserFirst)
        {
            AssertHeld(context, (p11!, a, 1), (p12!, b, 2));
            return;
        }
        AssertHeld(context, (p11!, a, 1));
        Assert.Equal((EntityState.Modified, (Rel.Passport?)null), (context.Entry(p12!).State, b.Passport));
        await AssertDeletedBySaveAsync(context, source, p12!);
        AssertHeld(context, (p11!, a, 1));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task Passports_handed_back_after_a_refused_save_end_as_ef_cores_do(bool bFirst, bool refuserFirst)
    {
        await using Rel.ShopContext context = OpenShop();
        (Rel.Customer a, Rel.Customer b, Rel.Passport? p11, Rel.Passport? p12, Rel.Customer refuser) = Seed(
            context,
            refuserFirst,
            bFirst,
            aHolds: true,
            bHolds: true
        );

        a.Passport = p12;
        await RefuseAsync(context, refuser);
        a.Passport = p11;
        b.Passport = p12;

        if (refuserFirst)
        {
            AssertHeld(context, (p11!, a, 1), (p12!, b, 2));
            return;
        }
        AssertHeld(context, (p11!, a, 1));
        Assert.Equal((EntityState.Modified, 2), (context.Entry(p12!).State, p12!.CustomerId));
        Assert.Equal((b, p12), (p12.Customer, b.Passport));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_new_passport_taken_away_after_a_refused_save_is_not_inserted(bool refuserFirst)
    {
        await using Rel.ShopContext context = OpenShop();
        (Rel.Customer a, _, _, _, Rel.Customer refuser) = Seed(
            context,
            refuserFirst,
            bFirst: false,
            aHolds: false,
            bHolds: false
        );
        var fresh = new Rel.Passport { Number = "n" };

        a.Passport = fresh;
        await RefuseAsync(context, refuser);
        a.Passport = null;

        Assert.Equal(refuserFirst ? EntityState.Detached : EntityState.Added, Detected(context, fresh));
        Assert.Equal(0, await context.SaveChangesAsync());
        Assert.Equal(EntityState.Detached, context.Entry(fresh).State);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_new_passport_swapped_back_after_a_refused_save_is_not_inserted(bool refuserFirst)
    {
        await using Rel.ShopContext context = OpenShop();
        (Rel.Customer a, _, Rel.Passport? p11, _, Rel.Customer refuser) = Seed(
            context,
            refuserFirst,
            bFirst: false,
            aHolds: true,
            bHolds: false
        );
        var fresh = new Rel.Passport { Number = "n" };

        a.Passport = fresh;
        await RefuseAsync(context, refuser);
        a.Passport = p11;

        Assert.Equal(refuserFirst ? EntityState.Detached : EntityState.Added, Detected(context, fresh));
        AssertHeld(context, (p11!, a, 1));
        Assert.Equal(0, await context.SaveChangesAsync());
        Assert.Equal(EntityState.Detached, context.Entry(fresh).State);
        AssertHeld(context, (p11!, a, 1));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_taken_passport_given_up_after_a_refused_save_is_orphaned(bool refuserFirst)
    {
        var source = new ScriptedSource();
        await using Rel.ShopContext context = OpenShop(source);
        (Rel.Customer a, Rel.Customer b, _, Rel.Passport? p12, Rel.Customer refuser) = Seed(
            context,
            refuserFirst,
            bFirst: false,
            aHolds: false,
            bHolds: true
        );

        a.Passport = p12;
        await RefuseAsync(context, refuser);
        a.Passport = null;

        if (refuserFirst)
        {
            AssertHeld(context, (p12!, b, 2));
            return;
        }
        Assert.Equal(EntityState.Modified, Detected(context, p12!));
        await AssertDeletedBySaveAsync(context, source, p12!);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_passports_customer_set_back_after_a_refused_save_ends_as_ef_cores_does(bool refuserFirst)
    {
        var source = new ScriptedSource();
        await using Rel.ShopContext context = OpenShop(source);
        (Rel.Customer a, Rel.Customer b, Rel.Passport? p11, Rel.Passport? p12, Rel.Customer refuser) = Seed(
            context,
            refuserFirst,
            bFirst: false,
            aHolds: true,
            bHolds: true
        );

        p12!.Customer = a;
        await RefuseAsync(context, refuser);
        p12.Customer = b;

        if (refuserFirst)
        {
            AssertHeld(context, (p11!, a, 1), (p12, b, 2));
            return;
        }
        Assert.Equal((EntityState.Unchanged, (Rel.Passport?)null), (Detected(context, p11!), a.Passport));
        Assert.Equal((EntityState.Modified, 2), (context.Entry(p12).State, p12.CustomerId));
        Assert.Equal((b, p12), (p12.Customer, b.Passport));
        source.Enqueue(ScriptStep.Rows(new StatementResult(1), new StatementResult(1)), ScriptStep.Ok());
        Assert.Equal(2, await context.SaveChangesAsync());
        string[] writes =
        [
            .. source
                .Sent.SelectMany(trip => trip)
                .Where(sql =>
                    sql.StartsWith("DELETE", StringComparison.Ordinal) || sql.StartsWith("UPDATE", StringComparison.Ordinal)
                ),
        ];
        Assert.Equal(2, writes.Length);
        Assert.Contains(writes, sql => sql.StartsWith("DELETE FROM \"Passport\"", StringComparison.Ordinal));
        Assert.Contains(writes, sql => sql.StartsWith("UPDATE \"Passport\"", StringComparison.Ordinal));
        Assert.Equal(EntityState.Detached, context.Entry(p11!).State);
        Assert.Equal((EntityState.Unchanged, 2), (context.Entry(p12).State, p12.CustomerId));
    }

    [Fact]
    public async Task A_tag_taken_out_again_after_a_refused_save_loses_its_join_row()
    {
        await using Rel.BlogContext context = OpenBlog();
        var post = new Rel.Post { Id = 7 };
        var tag = new Rel.Tag { Id = 1 };
        post.Tags.Add(tag);
        Rel.Post refuser = Seed(context, false, post, tag);

        post.Tags.Remove(tag);
        context.StateManager.DetectChanges();
        post.Tags.Add(tag);
        await RefuseAsync(context, refuser);
        post.Tags.Remove(tag);
        context.StateManager.DetectChanges();

        Assert.Equal(["7, 1 Deleted", "9, 99 Unchanged"], JoinRowStates(context, "PostTag"));
    }

    [Fact]
    public async Task Tracks_put_back_after_a_collection_refused_their_removal_keep_their_join_rows()
    {
        await using var context = new AlbumContext(Scripted.Options<AlbumContext>(new ScriptedSource()));
        var first = new Track { Id = 1 };
        var second = new Track { Id = 2 };
        var album = new Album { Id = 7, Tracks = { first, second } };
        context.Attach(album);
        ((Lockable<Album>)second.Albums).Locked = true;

        album.Tracks.Remove(first);
        album.Tracks.Remove(second);
        await Assert.ThrowsAsync<InvalidOperationException>(() => context.SaveChangesAsync());
        album.Tracks.Add(first);
        album.Tracks.Add(second);
        context.StateManager.DetectChanges();

        Assert.Equal(["7, 1 Unchanged", "7, 2 Unchanged"], JoinRowStates(context, "AlbumTrack"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_refused_save_corrected_instead_of_taken_back_saves_the_edit_once(bool throughCollections)
    {
        await using Rel.ShopContext context = OpenShop();
        (Rel.Customer first, Rel.Customer second, Rel.Order order, Rel.Customer refuser) = Seed(context, 3);

        if (throughCollections)
        {
            first.Orders.Remove(order);
            second.Orders.Add(order);
        }
        else
            order.Customer = second;
        await RefuseAsync(context, refuser);

        AssertOwned(context, order, EntityState.Modified, second, first);
        Assert.Single(second.Orders, member => ReferenceEquals(member, order));
    }

    [Fact]
    public async Task An_order_gained_beside_a_refused_duplicate_and_taken_out_stays_unchanged()
    {
        await using Rel.ShopContext context = OpenShop();
        (Rel.Customer first, Rel.Customer second, Rel.Order order, _) = Seed(context, 3);
        var duplicate = new Rel.Order { Id = 99 };

        second.Orders.Add(order);
        second.Orders.Add(duplicate);
        await Assert.ThrowsAsync<InvalidOperationException>(() => context.SaveChangesAsync());
        second.Orders.Remove(order);
        second.Orders.Remove(duplicate);

        AssertOwned(context, order, EntityState.Unchanged, first, second);
    }

    // The new customer's walk moves the order out of a collection the application already took it out of, then fails
    // when the profile it also claims would change key: the removal was never applied, so the next detection must still
    // see it.
    [Fact]
    public async Task A_removal_reached_by_a_failed_walk_reaches_the_next_detection()
    {
        await using Rel.ShopContext context = OpenShop();
        (Rel.Customer first, Rel.Customer second, Rel.Order order, _) = Seed(context, 3);
        var passport = new Rel.Passport { Id = 12, CustomerId = 2 };
        var profile = new Rel.Profile { CustomerId = 2 };
        context.Attach(passport);
        context.Attach(profile);

        first.Orders.Remove(order);
        passport.Customer = new Rel.Customer
        {
            Id = 5,
            Orders = { order },
            Profile = profile,
        };
        await Assert.ThrowsAsync<InvalidOperationException>(() => context.SaveChangesAsync());
        passport.Customer = second;

        // The removal severed the order, which waits for the save.
        Assert.Equal(EntityState.Unchanged, Detected(context, order));
        Assert.Null(order.Customer);
        Assert.DoesNotContain(order, first.Orders);
        InternalEntry entry = context.StateManager.Find(order)!;
        Assert.True(context.StateManager.Deletes.IsSevered(entry, entry.EntityType.ForeignKeys[0]));
        Assert.Same(second, profile.Customer);
    }

    [Fact]
    public async Task A_detection_that_succeeds_records_nothing_more()
    {
        await using Rel.ShopContext context = OpenShop();
        (Rel.Customer first, Rel.Customer second, Rel.Order order, _) = Seed(context, 3);

        order.Customer = second;
        second.Orders.Add(order);
        Assert.Equal(EntityState.Modified, context.Entry(order).State);
        second.Orders.Remove(order);

        Assert.Equal((EntityState.Modified, 2), (Detected(context, order), order.CustomerId));
        Assert.Same(second, order.Customer);
        Assert.DoesNotContain(order, first.Orders);
    }

    private static Rel.ShopContext OpenShop() => OpenShop(new ScriptedSource());

    private static Rel.ShopContext OpenShop(ScriptedSource source) => new(Scripted.Options<Rel.ShopContext>(source));

    // The save sends the one DELETE of the orphan, which leaves the tracker.
    private static async Task AssertDeletedBySaveAsync<TEntity>(DbContext context, ScriptedSource source, TEntity orphan)
        where TEntity : class
    {
        int sent = source.Sent.Count;
        source.Enqueue(ScriptStep.Rows(new StatementResult(1)));
        Assert.Equal(1, await context.SaveChangesAsync());
        Assert.StartsWith("DELETE", Assert.Single(Assert.Single(source.Sent.Skip(sent))), StringComparison.Ordinal);
        Assert.Equal(EntityState.Detached, context.Entry(orphan).State);
    }

    private static Rel.BlogContext OpenBlog() => new(Scripted.Options<Rel.BlogContext>(new ScriptedSource()));

    /// <summary>
    /// Customers 1 and 2, order 10 of the first, and customer 9 with its order 99, which refuses; <paramref name="refuserAt"/>
    /// is how many of the first three are attached before it.
    /// </summary>
    internal static (Rel.Customer First, Rel.Customer Second, Rel.Order Order, Rel.Customer Refuser) Seed(
        DbContext context,
        int refuserAt
    )
    {
        var first = new Rel.Customer { Id = 1 };
        var second = new Rel.Customer { Id = 2 };
        var order = new Rel.Order
        {
            Id = 10,
            CustomerId = 1,
            PlacedOn = Placed,
        };
        Rel.Customer refuser = Refuser();
        Action[] edited = [() => context.Attach(first), () => context.Attach(second), () => context.Attach(order)];
        for (int index = 0; index <= edited.Length; index++)
        {
            if (index == refuserAt)
                context.Attach(refuser);
            if (index < edited.Length)
                edited[index]();
        }
        return (first, second, order, refuser);
    }

    private static (Rel.Customer A, Rel.Customer B, Rel.Passport? P11, Rel.Passport? P12, Rel.Customer Refuser) Seed(
        Rel.ShopContext context,
        bool refuserFirst,
        bool bFirst,
        bool aHolds,
        bool bHolds
    )
    {
        var a = new Rel.Customer { Id = 1, Passport = aHolds ? new Rel.Passport { Id = 11, CustomerId = 1 } : null };
        var b = new Rel.Customer { Id = 2, Passport = bHolds ? new Rel.Passport { Id = 12, CustomerId = 2 } : null };
        Rel.Customer refuser = Refuser();
        if (refuserFirst)
            context.Attach(refuser);
        context.Attach(bFirst ? b : a);
        context.Attach(bFirst ? a : b);
        if (!refuserFirst)
            context.Attach(refuser);
        return (a, b, a.Passport, b.Passport, refuser);
    }

    private static Rel.Post Seed(Rel.BlogContext context, bool refuserFirst, Rel.Post post, Rel.Tag tag)
    {
        var refuser = new Rel.Post { Id = 9, Tags = { new Rel.Tag { Id = 99 } } };
        if (refuserFirst)
            context.Attach(refuser);
        context.Attach(post);
        context.Attach(tag);
        if (!refuserFirst)
            context.Attach(refuser);
        return refuser;
    }

    private static Rel.Customer Refuser() =>
        new()
        {
            Id = 9,
            Orders =
            {
                new Rel.Order
                {
                    Id = 99,
                    CustomerId = 9,
                    PlacedOn = Placed,
                },
            },
        };

    /// <summary>The refuser gains a second order 99, which fails the save; then it lets the duplicate go.</summary>
    internal static async Task RefuseAsync(DbContext context, Rel.Customer refuser)
    {
        var duplicate = new Rel.Order { Id = 99 };
        refuser.Orders.Add(duplicate);
        await Assert.ThrowsAsync<InvalidOperationException>(() => context.SaveChangesAsync());
        refuser.Orders.Remove(duplicate);
    }

    private static async Task RefuseAsync(Rel.BlogContext context, Rel.Post refuser)
    {
        var duplicate = new Rel.Tag { Id = 99 };
        refuser.Tags.Add(duplicate);
        await Assert.ThrowsAsync<InvalidOperationException>(() => context.SaveChangesAsync());
        refuser.Tags.Remove(duplicate);
    }

    private static EntityState Detected<TEntity>(DbContext context, TEntity entity)
        where TEntity : class
    {
        context.StateManager.DetectChanges();
        return context.Entry(entity).State;
    }

    internal static void AssertOwned(
        DbContext context,
        Rel.Order order,
        EntityState state,
        Rel.Customer owner,
        Rel.Customer other
    )
    {
        Assert.Equal((state, owner.Id), (Detected(context, order), order.CustomerId));
        Assert.Same(owner, order.Customer);
        Assert.Single(owner.Orders, member => ReferenceEquals(member, order));
        Assert.DoesNotContain(order, other.Orders);
    }

    private static void AssertHeld(DbContext context, params (Rel.Passport Passport, Rel.Customer Holder, int Key)[] expected)
    {
        context.StateManager.DetectChanges();
        foreach ((Rel.Passport passport, Rel.Customer holder, int key) in expected)
        {
            Assert.Equal((EntityState.Unchanged, key), (context.Entry(passport).State, passport.CustomerId));
            Assert.Equal((holder, passport), (passport.Customer, holder.Passport));
        }
    }

    private static string[] JoinRowStates(DbContext context, string joinType) =>
        [
            .. context
                .StateManager.Entries.Where(entry => entry.EntityType.Name.Contains(joinType, StringComparison.Ordinal))
                .Select(entry =>
                    $"{context.StateManager.TrackerOf(entry.EntityType).GetCompositeKey(entry).ToInvariantText()} {entry.State}"
                )
                .Order(StringComparer.Ordinal),
        ];

    public sealed class Crate
    {
        public int Id { get; set; }

        public ICollection<Box> Boxes { get; set; } = new List<Box>();
    }

    /// <summary>An optional dependent whose reference refuses any change once it is stuck.</summary>
    public sealed class Box
    {
        private Crate? crate;
        private bool stuck;

        public int Id { get; set; }

        public int? CrateId { get; set; }

        public Crate? Crate
        {
            get => crate;
            set =>
                crate =
                    stuck && !ReferenceEquals(value, crate)
                        ? throw new InvalidOperationException("A stuck box keeps its crate.")
                        : value;
        }

        public void Stick() => stuck = true;

        public void Unstick() => stuck = false;
    }

    public sealed class CrateContext(DbContextOptions options) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Crate>();
            modelBuilder.Entity<Box>();
        }
    }

    // The crate's boxes as a required relationship with Cascade, its key still nullable.
    public sealed class RequiredCrateContext(DbContextOptions options) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Crate>();
            modelBuilder
                .Entity<Box>()
                .HasOne(box => box.Crate)
                .WithMany(crate => crate.Boxes)
                .HasForeignKey(box => box.CrateId)
                .IsRequired()
                .OnDelete(Darkraise.Data.Metadata.DeleteBehavior.Cascade);
        }
    }

    public sealed class Album
    {
        public int Id { get; set; }

        public ICollection<Track> Tracks { get; set; } = new List<Track>();
    }

    public sealed class Track
    {
        public int Id { get; set; }

        public ICollection<Album> Albums { get; set; } = new Lockable<Album>();
    }

    /// <summary>A collection that refuses removals while it is locked.</summary>
    public sealed class Lockable<T> : Collection<T>
    {
        public bool Locked { get; set; }

        protected override void RemoveItem(int index)
        {
            if (Locked)
                throw new InvalidOperationException("The collection is locked.");
            base.RemoveItem(index);
        }
    }

    public sealed class AlbumContext(DbContextOptions options) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Album>();
            modelBuilder.Entity<Track>();
        }
    }
}
