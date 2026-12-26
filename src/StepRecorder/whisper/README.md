Files embedded in steprec.exe for the built-in transcription (see BuiltInWhisper.cs):

- `ggml-silero-v6.2.0.bin`: Silero speech detector (MIT), from huggingface.co/ggml-org/whisper-vad.
- `vcrt/`: Microsoft Visual C++ 2015-2022 x64 runtime 14.44.35112, from the Visual Studio Build Tools
  `VC\Redist` folder. whisper.cpp needs it and a clean Windows PC does not have it.

The whisper.cpp engine itself comes from the Whisper.net.Runtime NuGet packages (MIT) at build time.
