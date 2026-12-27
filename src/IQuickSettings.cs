using System.Collections.Generic;

/// <summary>What a tile shows.</summary>
sealed class TileState
{
    public bool On;
    /// <summary>Whether the computer has this at all.</summary>
    public bool Exists = true;
    /// <summary>The page of the Windows settings to open where Windows lets no program switch it, or else null.</summary>
    public string Page;
}

enum RowAction
{
    /// <summary>A click chooses the row.</summary>
    Choose,
    /// <summary>A click asks for a password, with which the row is then chosen.</summary>
    AskPassword,
    /// <summary>A click asks whether to disconnect.</summary>
    Disconnect,
    /// <summary>A click turns the row's switch.</summary>
    Switch,
    /// <summary>A click opens the row's page of the Windows settings.</summary>
    OpenPage,
    /// <summary>The row has radio buttons, one for each option.</summary>
    Pick,
}

/// <summary>A row of the list that belongs to a tile.</summary>
sealed class QuickRow
{
    public string Id, Name;
    /// <summary>The heading above the row and those that follow with the same one, or null.</summary>
    public string Group;
    /// <summary>The pale text on the right.</summary>
    public string Detail;
    public QuickArt Icon;
    /// <summary>Whether it is in use and marked.</summary>
    public bool Current;
    public RowAction Action;
    /// <summary>For a row with a switch.</summary>
    public bool On;
    /// <summary>For a row with radio buttons: their texts, and which of them is chosen.</summary>
    public string[] Options;
    public int Picked;
    public string Page;
}

sealed class QuickList
{
    public List<QuickRow> Rows = new List<QuickRow>();
    /// <summary>A text for below the rows, such as why there are none, or null.</summary>
    public string Note;
    /// <summary>A page of the Windows settings that helps with what the note says, or null.</summary>
    public string NotePage;
}

enum NetworkKind { None, Wired, Wifi }

/// <summary>How the computer is connected, for the icon next to the clock.</summary>
sealed class NetworkState
{
    public NetworkKind Kind;
    /// <summary>For Wi-Fi: from 1 to 4.</summary>
    public int Bars;
    public string Name;
    public bool HasInternet;
}

/// <summary>
/// Reads and changes what the quick settings show. Windows can take seconds to answer, so everything here
/// waits for it and belongs on background threads. What goes wrong is thrown, with a text for the user.
/// </summary>
interface IQuickSettings
{
    Dictionary<Tile, TileState> ReadTiles();
    QuickList ReadList(Tile tile);
    void SwitchTile(Tile tile, bool on);
    /// <summary>Does what a click on a row stands for, such as connecting, and waits for how it ends.</summary>
    void Choose(Tile tile, QuickRow row, string password);
    /// <summary>Looks for new networks or devices.</summary>
    void Scan(Tile tile);
    NetworkState ReadNetwork();
    /// <summary>Opens a page of the Windows settings or the web.</summary>
    void Open(string address);
    /// <summary>Closes the window of the Windows settings. Returns false if there is none to be seen.</summary>
    bool CloseSettings();
}
