using Meitou.Simulation;

namespace GuildQuests.Game;

/// <summary>
/// A click on the board (window thread), applied in the guild system's Inputs: <paramref name="Action"/> is accept / drop / deliver / complete /
/// reroll / trial, <paramref name="Id"/> the offer or quest id. Mod commands wait while the game is paused (World.Interface.cs): the window shows
/// the row as pending until a newer snapshot arrives.
/// </summary>
public sealed record BoardCommand(int Site, string Action, string Id) : SimCommand;

/// <summary>The window opened a board: publish its snapshot now (it is published every few seconds while a character is near anyway).</summary>
public sealed record BoardOpened(int Site) : SimCommand;
