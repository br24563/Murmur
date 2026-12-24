# Notices

Murmur contains code from [OsmoDive](https://github.com/shreyvaughn/osmodive) (MIT, Copyright (c) 2026 Shrey Vaughn), taken at commit 2a13713 and changed. Files that hold its code say so on their first line.

OsmoDive itself builds on four MIT projects, and parts of their work are in the code taken from it:

- [Freefall](https://github.com/walidboulanouar/freefall): command grammar in `Router.cs`, rules in `Safety.cs`, ideas in the ChatGPT connection.
- [Opensky](https://github.com/saadkamal/opensky): spoken clean-up in `Router.cs`, ideas in the ChatGPT connection.
- [OpenSkydive by Nexting](https://github.com/Nexting-ai/open-skydive): ideas in `Screen.cs` and `Input.cs`.
- [OpenSkydive by nafisfaysal](https://github.com/nafisfaysal/OpenSkydive).

All five license texts are in `licenses/`. They must stay with the code and with any copy of the app you share.

The app also uses these packages, each under its own license: FlaUI, NAudio, sherpa-onnx and SharpCompress. "Set up speech" downloads NVIDIA's Parakeet TDT 0.6B v2 model, trained by NVIDIA and licensed under [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/), in the form made by the sherpa-onnx project.

Murmur is not made or approved by OpenAI, Anthropic, Google, NVIDIA or Microsoft.
