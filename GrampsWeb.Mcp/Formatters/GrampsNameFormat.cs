namespace GrampsWeb.Mcp.Formatters;

/// <summary>
/// The one order names are shown in: title, given name, patronymic or matronymic, primary surname, the other
/// surnames, suffix ("Ivan Petrovich Petrov", "Maria Garcia Lopez"). <see cref="GrampsValueFormatter.FormatName"/>
/// builds it from a stored name. Profiles and timelines carry the names of linked people, which Gramps Web
/// formats; <see cref="Query"/> has it use this order instead of the tree's default format ("Surname, Given
/// Suffix" unless the server is set up otherwise), which puts a patronymic after the surname.
/// <c>/api/search/</c> does not take the parameter.
/// </summary>
internal static class GrampsNameFormat
{
    /// <summary>The order in Gramps name format codes.</summary>
    public const string Codes = "%t %f %y %m %o %s";

    /// <summary><see cref="Codes"/> as the <c>name_format</c> query parameter, URL-encoded.</summary>
    public const string Query = "name_format=%25t%20%25f%20%25y%20%25m%20%25o%20%25s";
}
