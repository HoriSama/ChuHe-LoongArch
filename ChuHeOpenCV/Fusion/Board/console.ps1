param([string]$Line,[int]$Delay=300)
$ErrorActionPreference='Stop'
$s=[IO.Ports.SerialPort]::new('COM8',115200)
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
 if ($s.ReadExisting() -notmatch 'root@ls2k1000:[^\r\n]*# ') {throw "COM8 board shell unavailable"}
 $s.Write($Line+[char]13)
 Start-Sleep -Milliseconds $Delay
 $s.ReadExisting()
} finally { $s.Dispose() }
