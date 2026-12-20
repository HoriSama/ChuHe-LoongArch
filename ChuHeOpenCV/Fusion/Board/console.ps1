param([string]$Line,[int]$Delay=300,[string]$Port="COM8",[int]$Baud=115200,[string]$BoardName="ls2k1000")
$ErrorActionPreference='Stop'
$s=[IO.Ports.SerialPort]::new($Port,$Baud)
try {
 for ($attempt=0; ; $attempt++) {
   try { $s.Open(); break }
   catch [System.UnauthorizedAccessException] {
     if ($attempt -ge 10) {throw}
     Start-Sleep -Milliseconds 250
   }
 }
 $s.Write([string][char]13)
 Start-Sleep -Milliseconds 220
 if ($s.ReadExisting() -notmatch ('(?m)^[\w.-]+@'+[regex]::Escape($BoardName)+'(?:[: ][^\r\n]*)?[#$] *$')) {throw "$Port board shell unavailable"}
 $s.Write($Line+[char]13)
 Start-Sleep -Milliseconds $Delay
 $s.ReadExisting()
} finally { $s.Dispose() }
