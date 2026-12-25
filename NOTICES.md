# Notices

Murmur contains code from [OsmoDive](https://github.com/shreyvaughn/osmodive) (MIT, Copyright (c) 2026 Shrey Vaughn), taken at commit 2a13713 and changed. Files that hold its code say so on their first line.

OsmoDive itself builds on four MIT projects, and parts of their work are in the code taken from it:

- [Freefall](https://github.com/walidboulanouar/freefall): command grammar in `Router.cs`, rules in `Safety.cs`, ideas in the ChatGPT connection.
- [Opensky](https://github.com/saadkamal/opensky): spoken clean-up in `Router.cs`, ideas in the ChatGPT connection.
- [OpenSkydive by Nexting](https://github.com/Nexting-ai/open-skydive): ideas in `Screen.cs` and `Input.cs`.
- [OpenSkydive by nafisfaysal](https://github.com/nafisfaysal/OpenSkydive).

These five license texts are in `licenses/`. They must stay with the code and with any copy of the app you share.

## Libraries in the app
The download also holds these libraries. Their license texts are in `licenses/` too.

| Library | Packages | License |
|---|---|---|
| [.NET](https://github.com/dotnet/runtime), with the parts for Windows apps, by Microsoft and the .NET Foundation | Microsoft.NETCore.App.Runtime, Microsoft.WindowsDesktop.App.Runtime, System.Management, System.Numerics.Tensors | MIT: `dotnet-LICENSE.TXT`. What it contains from others: `dotnet-THIRD-PARTY-NOTICES.TXT`. Both are only in the download |
| [FlaUI](https://github.com/FlaUI/FlaUI) | FlaUI.Core, FlaUI.UIA3 | MIT: `LICENSE.flaui` |
| [UIAutomation-Interop](https://github.com/Roemer/UIAutomation-Interop) | Interop.UIAutomationClient | MIT: `LICENSE.uiautomation-interop` |
| [NAudio](https://github.com/naudio/NAudio) | NAudio.Core, NAudio.Wasapi | MIT: `LICENSE.naudio` |
| [SharpCompress](https://github.com/adamhathcock/sharpcompress) | SharpCompress | MIT: `LICENSE.sharpcompress` |
| [sherpa-onnx](https://github.com/k2-fsa/sherpa-onnx) | org.k2fsa.sherpa.onnx, org.k2fsa.sherpa.onnx.runtime | Apache 2.0: `LICENSE.sherpa-onnx` |
| [ONNX Runtime](https://github.com/microsoft/onnxruntime), by Microsoft | comes with sherpa-onnx | MIT: `LICENSE.onnxruntime` |

The sherpa-onnx library has other projects built into it: kaldi-native-fbank, kaldi-decoder, kaldi-hmm-gmm, kaldi_native_io, kaldifst, OpenFst and simple-sentencepiece (all Apache 2.0), [JSON for Modern C++](https://github.com/nlohmann/json) (MIT) and [Darts-clone](https://github.com/s-yata/darts-clone) (BSD).

## The speech model
"Set up speech" downloads NVIDIA's Parakeet TDT 0.6B v2 model, trained by NVIDIA and licensed under [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/), in the form made by the sherpa-onnx project.

Murmur is not made or approved by OpenAI, Anthropic, Google, NVIDIA or Microsoft.
