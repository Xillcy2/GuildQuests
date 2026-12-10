// The two game layouts (MeitouMods/_dual/README.md). Up to 0.17.1 the game's interface types live in Meitou.Ui.dll / Meitou.Engine.dll and the
// population, faction, AI and body types in the Meitou.Simulation namespace itself; from 0.17.2-nightly.20261109 MeitouClient.dll holds the interface under
// Meitou.Game.Ui / Meitou.Game.Host, and Meitou.Simulation moved them into sub-namespaces. A file keeps its classic using lines (#if MEITOU_CLASSIC);
// the modern ones are here, for every file.
#if MEITOU_MODERN
global using Meitou.Game.Host;
global using Meitou.Game.Ui;
global using Meitou.Simulation.Ai;
global using Meitou.Simulation.Bodies;
global using Meitou.Simulation.Factions;
global using Meitou.Simulation.Population;
#endif
