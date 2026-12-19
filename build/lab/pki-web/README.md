# Lab PKI web server

`New-LabPkiWebServer.ps1` makes the lab PKI web server (LAB-PKIWEB01 in the design inventory) the HTTP home for CRLs and CA certificates. PKI Foundry for AD CS shows the command for your design on the **PKI web** step. That step appears when the design publishes CRLs.

## What it does

1. Installs IIS (`Web-Server`) with its management tools.
2. Creates `C:\PKI` and serves it as `http://<server>/pki/`.
3. Allows double escaping on that directory only, because delta CRL names end in `+`.
4. Makes sure `.crl`, `.crt`, and `.cer` have certificate MIME types.
5. With `-PublisherAccount`, grants each CA computer account Modify on the folder and shares it as `\\<server>\PKI`, so the CAs publish into it.

It asks you to type the computer name before it changes anything.

## What it does not do

It does not install AD CS, web enrollment, or an Online Responder, and it does not create the DNS alias. It refuses a computer with a CA, an existing `/pki` virtual directory, or an existing share of the same name. It does not restart the computer.

An offline root cannot reach the share. Copy its `.crl` and `.crt` into `C:\PKI` each time it publishes a CRL.
