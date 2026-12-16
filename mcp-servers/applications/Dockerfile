# Build context: mcp-servers/ (see docker-compose.yml in the repository root)
FROM python:3.12.8-alpine3.21
WORKDIR /app
ENV PYTHONUNBUFFERED=1 PYTHONDONTWRITEBYTECODE=1 HOST=0.0.0.0 PORT=8080
COPY requirements.txt .
COPY applications/requirements.txt applications/
RUN pip install --no-cache-dir -r applications/requirements.txt
COPY common/ common/
COPY applications/ applications/
USER nobody
EXPOSE 8080
HEALTHCHECK --interval=10s --timeout=3s --start-period=10s --retries=5 CMD ["python", "-c", "import urllib.request; urllib.request.urlopen('http://127.0.0.1:8080/health/live', timeout=2)"]
CMD ["python", "-m", "applications.server"]
