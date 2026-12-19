// Compatibility entry point for older installations and the CLI smoke check.
console.log('Usa il telecomando Echo sul server. Vedi tools/alexa/SERVER.md.');
if (!process.argv.includes('--help')) process.exitCode = 1;
