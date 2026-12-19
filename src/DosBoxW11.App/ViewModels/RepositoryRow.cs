namespace DosBoxW11.App.ViewModels;

/// <summary>
/// One row of covers in the Repository grid. The grid is a virtualised list of rows, so only the rows on
/// screen are created, however many games the folder holds.
/// </summary>
public sealed class RepositoryRow
{
    public RepositoryRow(IReadOnlyList<RepositoryGroupViewModel> cards) => Cards = cards;

    public IReadOnlyList<RepositoryGroupViewModel> Cards { get; }

    public bool SameCards(IReadOnlyList<RepositoryGroupViewModel> other)
    {
        if (other.Count != Cards.Count)
        {
            return false;
        }

        for (var i = 0; i < other.Count; i++)
        {
            if (!ReferenceEquals(other[i], Cards[i]))
            {
                return false;
            }
        }

        return true;
    }
}
