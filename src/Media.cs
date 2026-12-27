using System;
using System.Collections.Generic;
using System.Windows.Media;

/// <summary>Something that a program plays, as it told Windows.</summary>
sealed class Playing
{
    public string Id, App, Title, Artist;
    /// <summary>The program's icon and the picture of what it plays, or null.</summary>
    public ImageSource Icon, Cover;
    public bool IsPlaying;
    /// <summary>Whether it is the one that Windows would show and that the media keys act on.</summary>
    public bool IsCurrent;
    public bool CanToggle, CanGoBack, CanGoOn;
}

enum MediaKey { Toggle, Previous, Next }

/// <summary>What the programs play. Reading and pressing can take a while, so both are for background threads.</summary>
interface IMedia
{
    List<Playing> List();
    void Press(string id, MediaKey key);
}
