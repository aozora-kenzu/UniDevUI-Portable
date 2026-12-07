namespace UniDevUI.Core.Models;

public delegate void BiLogger(string level, string enMsg, string idMsg);

public sealed record ProgressEvent(
    string Stage,
    double Percent,
    long Downloaded = 0,
    long Total = -1,
    double SpeedBps = 0,
    string Detail = "");
