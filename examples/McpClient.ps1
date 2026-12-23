#requires -Version 7
# Tiny stdio client for the examples. The caller supplies one exact game pipe.
function Send-ExampleRpc($Client, [string]$Method, [hashtable]$Body, [switch]$Notification) {
    $child = $Client.Server
    if ($child.HasExited) { throw 'The MCP server exited. No reconnect.' }
    $message = @{jsonrpc='2.0'; method=$Method; params=$Body}
    if (!$Notification) { $message.id = ++$Client.Serial }
    $child.StandardInput.WriteLine(($message | ConvertTo-Json -Depth 24 -Compress))
    $child.StandardInput.Flush()
    if ($Notification) { return }
    $timer = [Diagnostics.Stopwatch]::StartNew()
    do {
        $line = $child.StandardOutput.ReadLineAsync()
        $remaining = 42000 - [int]$timer.ElapsedMilliseconds
        if ($remaining -le 0 -or !$line.Wait($remaining)) { throw "MCP timeout during $Method. No retry." }
        if (!$line.Result) { throw "MCP closed during $Method." }
        try { $reply = $line.Result | ConvertFrom-Json -Depth 64 }
        catch { throw 'Invalid MCP reply.' }
    } while ($reply.id -ne $message.id)
    if ($reply.error) { throw "MCP error $($reply.error.code) during $Method." }
    return $reply.result
}

function Close-ExampleMcp($Client) {
    if (!$Client) { return }
    try {
        $Client.Server.StandardInput.Close()
        $null = $Client.Server.WaitForExit(4000)
    } finally { $Client.Server.Dispose() }
}

function Open-ExampleMcp([string]$Cli, [string]$Pipe) {
    if ($Pipe -cnotmatch '^DalamudMCP\.[1-9][0-9]*\.[a-f0-9]{8}\z') { throw 'Expected a single explicit game pipe.' }
    $startup = [Diagnostics.ProcessStartInfo]::new((Resolve-Path -LiteralPath $Cli -ErrorAction Stop).Path)
    $startup.UseShellExecute = $false
    $startup.CreateNoWindow = $true
    $startup.RedirectStandardInput = $true
    $startup.RedirectStandardOutput = $true
    $startup.RedirectStandardError = $true
    $startup.StandardInputEncoding = [Text.UTF8Encoding]::new($false)
    $startup.StandardOutputEncoding = [Text.UTF8Encoding]::new($false)
    foreach ($argument in '--pipe',$Pipe,'serve','mcp') { $startup.ArgumentList.Add($argument) }
    $client = @{Server=[Diagnostics.Process]::Start($startup); Serial=0}
    try {
        $client.Diagnostics = $client.Server.StandardError.ReadToEndAsync()
        $hello = Send-ExampleRpc $client initialize @{
            protocolVersion='2025-06-18'; capabilities=@{}; clientInfo=@{name='addon-example'; version='1.0'}
        }
        if (!$hello.protocolVersion -or $null -eq $hello.capabilities.tools) { throw 'Server has no tools.' }
        Send-ExampleRpc $client notifications/initialized @{} -Notification
        $client.Tools = @((Send-ExampleRpc $client tools/list @{}).tools.name)
        return $client
    } catch {
        Close-ExampleMcp $client
        throw
    }
}

function Invoke-ExampleTool($Client, [string]$Tool, [hashtable]$Arguments = @{}) {
    if ($Tool -cnotin $Client.Tools) { throw "MCP tool unavailable: $Tool" }
    $reply = Send-ExampleRpc $Client tools/call @{name=$Tool; arguments=$Arguments}
    if ($reply.isError -or $null -eq $reply.structuredContent) { throw "MCP request declined: $Tool" }
    return $reply.structuredContent
}
