using System.ComponentModel.DataAnnotations;
using Npgsql;

namespace Portal.Api;

public sealed class PageQuery
{
    [Range(0, int.MaxValue)]
    public int Offset { get; init; }

    [Range(1, 100)]
    public int Limit { get; init; } = 20;

    public void AddParameters(NpgsqlCommand command)
    {
        command.Parameters.AddWithValue("Limit", Limit);
        command.Parameters.AddWithValue("Offset", Offset);
    }
}
