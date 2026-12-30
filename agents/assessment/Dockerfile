FROM python:3.12.8-alpine3.21
WORKDIR /app
ENV PYTHONUNBUFFERED=1 PYTHONDONTWRITEBYTECODE=1
COPY agents/common/requirements.txt .
RUN pip install --no-cache-dir -r requirements.txt
COPY mcp-servers/applications/records.py applications/records.py
COPY agents/common/agent_common/ agent_common/
COPY agents/assessment/assessment/ assessment/
USER nobody
CMD ["python", "-m", "assessment.worker"]
