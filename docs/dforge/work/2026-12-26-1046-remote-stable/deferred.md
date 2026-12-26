# What this part leaves for later

## 1. What a jump host uses is in the log alone
- Kind: later
- Why: the `Info` of a hop cannot be reached from the connection behind it; parts 9 and 10 both worked around it. A member can come without a break
- Affects: nothing

## 2. Two connectors for the same agent are not equal
- Kind: later
- Why: two sessions of one connection that forward two `new PageantConnector()`, or two `SshAgentConnector.NamedPipe("x")`, are refused, because the connectors are compared by reference. One object for both works; a comparison by value can come without a break
- Affects: nothing

## 3. Speed on macOS, arm64 and a real network
- Kind: later
- Why: the harness needs Linux on x64 with AVX2 and measures over loopback. No machine of the other kinds is at hand
- Affects: nothing

## 4. A Poly1305 with 256-bit vectors
- Kind: later
- Why: it is about half of the cipher's time in the wide build, but it is worth its review only when a row misses its bar for it; phase 16 may take it as one of its three mends
- Affects: nothing

## 5. Members that can come without a break
- Kind: later
- Why: `RemoteProtocolException.Limit`, the size of a short host key on `SshAlgorithmException`, a half close of a tunnel, `HostKeyContext.AllowsBareKey`, public constructors of exceptions for an application's tests. Each waits for somebody who needs it
- Affects: nothing
