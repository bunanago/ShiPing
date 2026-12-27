$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$compiler = Join-Path $framework 'csc.exe'
$metadata = Join-Path $env:WINDIR 'System32\WinMetadata'
$cscOptions = @('/nologo','/optimize+','/platform:anycpu','/codepage:65001','/langversion:5','/warn:4')
foreach ($dll in @('System','System.Core','System.Drawing','System.Windows.Forms','System.Xml','System.Xaml','System.Runtime','System.Runtime.InteropServices.WindowsRuntime','System.Runtime.WindowsRuntime','System.Runtime.Serialization','Microsoft.VisualBasic','WPF\WindowsBase','WPF\PresentationCore','WPF\PresentationFramework')) {
    $cscOptions += '/reference:' + (Join-Path $framework ($dll+'.dll'))
}
foreach ($name in @('Foundation','Graphics','Globalization','Media','Storage','ApplicationModel','System','UI')) {
    $cscOptions += '/reference:' + (Join-Path $metadata ('Windows.'+$name+'.winmd'))
}
