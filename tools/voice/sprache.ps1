# Erzeugt zwei Sprachdateien mit den Stimmen von Windows, ohne Ton auszugeben: sprache.ps1 <Ordner>
param([Parameter(Mandatory)][string]$Ordner)
Add-Type -AssemblyName System.Speech
$format = New-Object System.Speech.AudioFormat.SpeechAudioFormatInfo(48000, 'Sixteen', 'Mono')
$voices = @((New-Object System.Speech.Synthesis.SpeechSynthesizer).GetInstalledVoices() | ForEach-Object { $_.VoiceInfo.Name })
$texts = @('a', 'I found a key in the library. Do you want to open the door on the left, or should we look at the kitchen first? Wait for me, I am coming back through the hallway.'),
         @('b', 'The puzzle in the parlor is already solved. There are three boxes, and only one of them is telling the truth. Let us draft another room before we run out of steps.')
for ($i = 0; $i -lt 2; $i++) {
    $speaker = New-Object System.Speech.Synthesis.SpeechSynthesizer
    $speaker.SelectVoice($voices[[Math]::Min($i, $voices.Count - 1)])
    $speaker.SetOutputToWaveFile((Join-Path $Ordner "$($texts[$i][0]).wav"), $format)
    $speaker.Speak($texts[$i][1])
    $speaker.Dispose()
}
"Stimmen: $($voices -join ', ')"
