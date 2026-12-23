[CmdletBinding()]
param([Parameter(Mandatory = $true)][scriptblock]$Command)

# A fresh DOTNET_CLI_HOME resets the SDK's tool-path sentinel. Guard probes too.
# Never write or roll back HKCU/HKLM Path. Children inherit the process flag.
$previousAddTools = $env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH
try {
  $env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH = 'false'
  & $Command
} finally {
  $env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH = $previousAddTools
}
