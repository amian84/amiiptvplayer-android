# AmiIptv.Presentation

Shared presentation layer of the AmiIptv apps: view-models and
presentation logic over AmiIptv.Core and AmiIptvParser, platform-free
net10.0. Each app plugs in its own views, navigation, file sharing,
UI dispatcher and player through the contracts in
`AmiIptvPlayer.App.Services` (`INavigationService`,
`IPlatformFileService`, `IUiDispatcher`).
