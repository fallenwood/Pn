ProxyNet
---

A simple tool to proxy git requests through HTTP or SOCKS5 proxies on Windows.

```
# ~/.ssh/config

Host github.com
  HostName github.com
  User git
  Port 22
  ProxyCommand pn --proxy-type http --proxy <host>:<port> --target-host %h --target-port %p
```

For a SOCKS5 proxy, use:

```
ProxyCommand pn --proxy-type socks5 --proxy <host>:<port> --target-host %h --target-port %p
```
