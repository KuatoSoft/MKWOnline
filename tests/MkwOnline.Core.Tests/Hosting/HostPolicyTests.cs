using MkwOnline.Core.Hosting;
using MkwOnline.Core.ZeroTier;

namespace MkwOnline.Core.Tests.Hosting;

/// <summary>Les deux failles les plus graves de la v1 : acceptation automatique et faux ban.</summary>
public class HostPolicyTests
{
    private const string Host = "1111111111";
    private const string Stranger = "2222222222";
    private const string Banned = "3333333333";

    private static CentralMember M(string node, bool authorized) => new(node, "", authorized, null, 0);

    [Fact]
    public void A_stranger_is_never_accepted_automatically()
    {
        var result = HostPolicy.Evaluate([M(Host, true), M(Stranger, false)], Host, new HashSet<string>());

        Assert.Equal(MemberState.Pending, result.Rows.Single(r => r.Member.NodeId == Stranger).State);
        Assert.Empty(result.ToDeauthorize);
        Assert.False(result.AuthorizeHost);
    }

    [Fact]
    public void The_host_pc_is_authorized_automatically()
        => Assert.True(HostPolicy.Evaluate([M(Host, false)], Host, new HashSet<string>()).AuthorizeHost);

    [Fact]
    public void A_banned_player_who_came_back_authorized_is_removed_again()
    {
        var result = HostPolicy.Evaluate([M(Host, true), M(Banned, true)], Host, new HashSet<string> { Banned });

        Assert.Equal([Banned], result.ToDeauthorize);
        Assert.Equal(MemberState.Banned, result.Rows.Single(r => r.Member.NodeId == Banned).State);
    }

    [Fact]
    public void Banning_the_host_has_no_effect_on_the_host()
    {
        var result = HostPolicy.Evaluate([M(Host, true)], Host, new HashSet<string> { Host });
        Assert.Equal(MemberState.Host, result.Rows.Single().State);
        Assert.Empty(result.ToDeauthorize);
    }

    [Fact]
    public void The_host_line_gets_the_host_pseudo()
        => Assert.Equal("Nova", HostPolicy.Evaluate([M(Host, true)], Host, new HashSet<string>(), "  Nova ").RenameHostTo);

    [Fact]
    public void No_rename_when_the_pseudo_is_already_there_or_not_chosen()
    {
        var named = new CentralMember(Host, "Nova", true, null, 0);
        Assert.Null(HostPolicy.Evaluate([named], Host, new HashSet<string>(), "Nova").RenameHostTo);
        Assert.Null(HostPolicy.Evaluate([M(Host, true)], Host, new HashSet<string>(), null).RenameHostTo);
        Assert.Null(HostPolicy.Evaluate([M(Host, true)], Host, new HashSet<string>(), "   ").RenameHostTo);
    }

    [Fact]
    public void The_host_pseudo_is_never_written_on_another_player()
        => Assert.Null(HostPolicy.Evaluate([M(Stranger, false)], Host, new HashSet<string>(), "Nova").RenameHostTo);

    [Fact]
    public void The_host_moves_to_dot_one_only_if_it_is_free()
    {
        CentralMember At(string node, string ip) => new(node, "", true, ip, 0);
        Assert.Equal("172.30.1.1", HostPolicy.HostIpToAssign([At(Host, "172.30.1.130")], Host));
        Assert.Null(HostPolicy.HostIpToAssign([At(Host, "172.30.1.1")], Host));
        Assert.Null(HostPolicy.HostIpToAssign([At(Host, "172.30.1.130"), At(Stranger, "172.30.1.1")], Host));
        Assert.Equal("172.30.1.1", HostPolicy.HostIpFor("172.30.1.83"));
    }

    [Fact]
    public void Rows_show_host_first_then_pending_requests()
    {
        var result = HostPolicy.Evaluate([M("4444444444", true), M(Stranger, false), M(Host, true)], Host, new HashSet<string>());
        Assert.Equal([MemberState.Host, MemberState.Pending, MemberState.Accepted], result.Rows.Select(r => r.State));
    }
}
