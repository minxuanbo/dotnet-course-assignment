using Graduation.Application.Batches;

namespace Graduation.Web.Models;

public sealed record BatchList(BatchPage Results, short? Year, int Page, int PageSize);
