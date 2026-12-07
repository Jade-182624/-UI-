#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""方案C 实验用本地服务：提供模块 SWF、宽松 crossdomain、并记录所有请求。
用法: python srv.py [port]
"""
import os, sys, threading
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer

ROOT = os.path.dirname(os.path.abspath(__file__))
LOG = os.path.join(ROOT, 'srv.log')

CROSS = (b'<?xml version="1.0"?>'
         b'<!DOCTYPE cross-domain-policy SYSTEM "http://www.adobe.com/xml/dtds/cross-domain-policy.dtd">'
         b'<cross-domain-policy><site-control permitted-cross-domain-policies="all"/>'
         b'<allow-access-from domain="*" to-ports="*" secure="false"/>'
         b'</cross-domain-policy>')


class H(BaseHTTPRequestHandler):
    def log_message(self, fmt, *a):
        pass

    def _note(self, extra=''):
        line = '%s %s %s%s\n' % (
            __import__('time').strftime('%H:%M:%S'), self.client_address[0], self.path, extra)
        with open(LOG, 'a', encoding='utf-8') as f:
            f.write(line)
        print(line, end='', flush=True)

    def do_GET(self):
        self._note(' ua=' + self.headers.get('User-Agent', '?')[:40])
        if self.path.startswith('/crossdomain'):
            body, ctype = CROSS, 'text/x-cross-domain-policy'
        elif self.path.split('?')[0] in ('/m.swf', '/module.swf'):
            p = os.path.join(ROOT, 'm.swf')
            if not os.path.exists(p):
                self.send_error(404); return
            body = open(p, 'rb').read()
            ctype = 'application/x-shockwave-flash'
        elif self.path.split('?')[0].lower().endswith('.swf'):
            name = os.path.basename(self.path.split('?')[0])
            p = os.path.join(ROOT, name)
            if not os.path.exists(p):
                self.send_error(404); return
            body = open(p, 'rb').read()
            ctype = 'application/x-shockwave-flash'
        else:
            body, ctype = b'ok', 'text/plain'
        self.send_response(200)
        self.send_header('Content-Type', ctype)
        self.send_header('Content-Length', str(len(body)))
        self.send_header('Access-Control-Allow-Origin', '*')
        self.end_headers()
        self.wfile.write(body)


if __name__ == '__main__':
    port = int(sys.argv[1]) if len(sys.argv) > 1 else 8787
    open(LOG, 'w').close()
    srv = ThreadingHTTPServer(('127.0.0.1', port), H)
    print('serving on 127.0.0.1:%d, log=%s' % (port, LOG), flush=True)
    srv.serve_forever()
