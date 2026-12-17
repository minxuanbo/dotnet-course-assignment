using Graduation.Application.Applications;
using Graduation.Application.Batches;
using Graduation.Application.Topics;

namespace Graduation.Web.Models;

public sealed record OverviewLink(string Label, string Url, string Icon, int? Total);

public sealed class WorkspaceOverview
{
    public List<OverviewLink> Links { get; } = [];
    public TopicCatalog? Catalog { get; set; }
    public BatchAllowance? Allowance { get; set; }
    public Batch? Batch { get; set; }
    public InvitationInbox? Inbox { get; set; }
    public bool Incomplete => Links.Any(link => link.Total is null);
}
