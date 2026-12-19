"""Builds README.pdf from README.md + the docs appendices using headless Chrome/Edge. Run: python scripts/build-readme-pdf.py"""
import pathlib, subprocess, sys, markdown
root = pathlib.Path(__file__).resolve().parent.parent
parts = [("README.md", None), ("docs/PACKAGING.md", "Appendix A"), ("docs/DEPLOYMENT_AZURE.md", "Appendix B"), ("docs/TEST_MAPPING.md", "Appendix C"), ("docs/DEMO_SCENARIOS.md", "Appendix D")]
body = []
for path, label in parts:
    html = markdown.markdown((root / path).read_text(encoding="utf-8"), extensions=["tables", "fenced_code", "sane_lists"])
    if label: html = f'<div style="page-break-before:always"></div><p class="appendix">{label} - {path}</p>' + html
    body.append(html)
css = "body{font-family:Segoe UI,Arial,sans-serif;font-size:10.5px;line-height:1.45;margin:0 8px;color:#111}h1{font-size:22px}h2{font-size:16px;border-bottom:1px solid #ccc;padding-bottom:3px;margin-top:20px}h3{font-size:13px}table{border-collapse:collapse;margin:8px 0;width:100%}td,th{border:1px solid #bbb;padding:3px 5px;vertical-align:top}th{background:#eef}code{background:#f3f4f6;padding:0 2px;font-size:10px}pre{background:#f3f4f6;padding:6px;overflow-x:auto;white-space:pre-wrap}pre code{background:none}img{max-width:100%}.appendix{color:#555;font-weight:bold}blockquote{border-left:3px solid #c70;background:#fff8ec;margin:6px 0;padding:4px 10px}"
out = root / "scripts" / "_readme.html"
out.write_text(f'<html><head><meta charset="utf-8"><base href="{root.as_uri()}/"><style>{css}</style></head><body>{"".join(body)}</body></html>', encoding="utf-8")
browser = next((p for p in [r"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe", r"C:\Program Files\Google\Chrome\Application\chrome.exe"] if pathlib.Path(p).exists()), None)
if not browser: sys.exit("No Chrome/Edge found")
subprocess.run([browser, "--headless=new", "--disable-gpu", "--no-pdf-header-footer", f"--print-to-pdf={root / 'README.pdf'}", out.as_uri()], check=True)
out.unlink()
print("README.pdf written")
