FROM python:3.12.8-alpine3.21
WORKDIR /app
ENV PYTHONUNBUFFERED=1 PYTHONDONTWRITEBYTECODE=1
COPY agents/intake/requirements.txt .
RUN pip install --no-cache-dir -r requirements.txt
COPY mcp-servers/applications/records.py applications/records.py
COPY agents/intake/intake/ intake/
USER nobody
CMD ["python", "-m", "intake.worker"]
