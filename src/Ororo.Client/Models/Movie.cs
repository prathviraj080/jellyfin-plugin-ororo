namespace Ororo.Client.Models;

/// <summary>A movie from <c>GET /movies</c>.</summary>
public sealed class Movie : CatalogItem
{
}

/// <summary>Response wrapper for <c>GET /movies</c>.</summary>
internal sealed class MovieList
{
    public List<Movie>? Movies { get; set; }
}
